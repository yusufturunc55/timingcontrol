using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;
using K = App.Tests.Revizyon81StartHazirlikTests;

namespace App.Tests;

/// <summary>
/// Revizyon 84: fiziksel START (reader Time Stamp girişi → "ab..0a2c" kaydı, canlı veri bağlantısından) ve Yarışı Sıfırla. Reader yerel TCP
/// dinleyicisi (127.0.0.1) — gerçek cihaz yok; gerçek düğme doğrulaması sahada ayrıca yapılır. Referans saat sahte kaynak.
/// </summary>
public class Revizyon84FizikselStartTests
{
    private static StartPrepTarget T(Race r) => new(r.Id, 0, r.Name);

    private static DateTime? Gun(EventRuntime rt, Race r) => rt.Engine.Races.Single(x => x.Id == r.Id).GunTime;

    /// <summary>Reader'ın zaman damgası kaydı (belgedeki biçim; ek baytlar sahadaki Elite'teki gibi).</summary>
    internal static string Stamp(DateTime t, string extra = "3182")
    {
        string body = string.Create(CultureInfo.InvariantCulture,
            $"010a2c{t:yyMMdd}{(int)t.DayOfWeek:00}{t:HHmmss}{t.Millisecond / 10:x2}{extra}");
        return "ab" + body + Lrc.Compute(body).ToString("x2");
    }

    /// <summary>Ham satır gönderebilen sahte reader (chip ve zaman damgası kayıtları).</summary>
    internal sealed class RawReader : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private TcpClient? _client;

        public RawReader() => _listener.Start();

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptAsync() => _client = await _listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));

        public async Task SendAsync(string line)
        {
            await _client!.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"));
            await Task.Delay(15);
        }

        public async Task TagsAsync(string chip, int count, Func<DateTime> readerTime)
        {
            for (int i = 0; i < count; i++) await SendAsync(IpicoLineBuilder.BuildTagLine(1, chip, 0, 0, readerTime()));
        }

        public ValueTask DisposeAsync()
        {
            _client?.Dispose();
            _listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<ReaderRuntime> Connect(EventRuntime rt, RawReader fake, int pointId, bool green = true)
    {
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, pointId, connect: false).Reader;
        rt.Connect(reader.Config.Id);
        await fake.AcceptAsync();
        await K.WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
        await fake.TagsAsync("058000009999", 6, () => DateTime.Now);   // saat tahmini için okuma (eşleşmeyen chip)
        await K.WaitUntil(() => reader.TagReads >= 6, "okumalar işlendi");
        if (green) rt.ReferenceClock = await K.Reference(TimeSpan.Zero);
        return reader;
    }

    private static async Task<PhysicalStartEvent> Press(EventRuntime rt, RawReader fake, DateTime readerTime, string extra = "3182")
    {
        var before = rt.LastPhysicalStart;
        await fake.SendAsync(Stamp(readerTime, extra));
        await K.WaitUntil(() => rt.LastPhysicalStart is { } e && !ReferenceEquals(e, before) && e.ReaderTime == TruncHundredths(readerTime), "fiziksel START değerlendirildi");
        return rt.LastPhysicalStart!;
    }

    private static DateTime TruncHundredths(DateTime t) => new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second).AddMilliseconds(t.Millisecond / 10 * 10);

    [Fact]
    public async Task Fiziksel_start_hazir_mesafeyi_reader_zaman_damgasiyla_baslatir_ikinci_kayit_ve_ikinci_basis_degistirmez()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        var athlete = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ayşe", "Yılmaz", races[1].Id, "TUR", "", "K", "30-34", null));
        await using var fake = new RawReader();
        var reader = await Connect(rt, fake, rt.MainFinish!.Id);
        try
        {
            rt.SelectStartTarget(T(races[1]), "test");   // yalnızca 10K hazır
            long tagsBefore = reader.TagReads;
            var pressAt = DateTime.Now.AddMilliseconds(-500);
            var ev = await Press(rt, fake, pressAt);
            Assert.True(ev.Accepted, ev.Reason);
            Assert.Equal(["10K"], ev.Targets);
            var gun = TruncHundredths(pressAt);
            Assert.Equal(gun, ev.Gun);
            Assert.Equal(gun, Gun(rt, races[1]));            // resmi Gun Start = reader zaman damgası (yüzde bir dahil), bilgisayar saati değil
            Assert.Null(Gun(rt, races[0]));                    // hazır olmayan mesafeler başlamaz
            Assert.Null(Gun(rt, races[2]));
            Assert.True(rt.OfficialStartRunning);

            // Aynı basışın ikinci kaydı (~0,3 sn sonra) yok sayılır.
            var second = await Press(rt, fake, pressAt.AddMilliseconds(290), "3183");
            Assert.False(second.Accepted);
            Assert.True(second.SamePress);
            // Daha sonraki ikinci basış resmi startı değiştirmez.
            await Task.Delay(50);
            var again = await Press(rt, fake, DateTime.Now.AddSeconds(4));
            Assert.False(again.Accepted);
            Assert.Equal(gun, Gun(rt, races[1]));

            // Zaman damgası chip okuması değildir: sporcuya geçiş / bireysel derece yazılmadı, chip sayacı değişmedi.
            Assert.Empty(rt.Engine.GetCrossings(athlete.Id));
            Assert.Equal(tagsBefore, reader.TagReads);
            Assert.Null(rt.Engine.GetResult(athlete.Id)?.GunTime);
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Fiziksel_start_reddedilir_hazirlik_yok_eski_paket_saat_dogrulanmamis_kismi_start()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        await using var fake = new RawReader();
        var reader = await Connect(rt, fake, rt.MainFinish!.Id, green: false);
        try
        {
            // Saat doğrulanmamış (kırmızı): hazırlık olsa bile START yok, neden bildirilir.
            Assert.Equal(ReaderLightColor.Red, rt.GetReaderLight(reader).Color);
            var red = await Press(rt, fake, DateTime.Now);
            Assert.False(red.Accepted);
            Assert.Contains("zamanı doğrulanmamış", red.Reason, StringComparison.Ordinal);

            rt.ReferenceClock = await K.Reference(TimeSpan.Zero);
            await Task.Delay(3100);   // aynı basış penceresi dışı
            // Hazır (seçili) mesafe yok.
            var none = await Press(rt, fake, DateTime.Now);
            Assert.False(none.Accepted);
            Assert.Contains("seçili", none.Reason, StringComparison.Ordinal);

            // Geçmişten kalan / yeniden gönderilen paket (reader zamanı 2 dk önce) yarış başlatmaz.
            rt.SelectStartTarget(T(races[0]), "test");
            var stale = await Press(rt, fake, DateTime.Now.AddMinutes(-2));
            Assert.False(stale.Accepted);
            Assert.Contains("Eski ya da yeniden gönderilmiş", stale.Reason, StringComparison.Ordinal);
            Assert.All(rt.Engine.Races, r => Assert.Null(r.GunTime));

        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Start_gorevi_olmayan_reader_ve_icerik_aktarimi_start_vermez()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        // Ortak S/F değil ve parkurda Start yok: Finish noktasında START rolü yok.
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        await using var fake = new RawReader();
        await Connect(rt, fake, rt.MainFinish!.Id);
        try
        {
            var ev = await Press(rt, fake, DateTime.Now);
            Assert.False(ev.Accepted);
            Assert.Contains("START görevi yok", ev.Reason, StringComparison.Ordinal);
            Assert.Null(Gun(rt, race));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }

        // Sonradan içe aktarılan dosyadaki zaman damgası (canlı değil) değerlendirilmez.
        var file = dir.File("pass.txt");
        File.WriteAllText(file, Stamp(DateTime.Now) + "\n");
        var before = rt.LastPhysicalStart;
        rt.ImportPassFile(file, rt.Readers[0].Config.Id);
        await Task.Delay(300);
        Assert.Same(before, rt.LastPhysicalStart);
        Assert.Null(Gun(rt, race));
    }

    [Fact]
    public async Task Yarisi_sifirla_secilen_mesafeyi_baslamamis_duruma_getirir_ham_okuma_sporcu_reader_korunur_eski_okuma_karismaz()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        foreach (var x in rt.Engine.Races.ToList()) rt.SaveRace(x with { MinLapSeconds = 1, Laps = 1 });   // tek tur: start + finish geçişi
        rt.SetCooldown(1);   // ortak halıda start ve finish geçişi ayrı geçiş olsun (reader bağlanmadan önce)
        var a10 = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ayşe", "Yılmaz", races[1].Id, "TUR", "", "K", "30-34", null));
        var a5 = rt.SaveAthlete(new Athlete(0, "201", "058000000201", "Ali", "Kaya", races[0].Id, "TUR", "", "E", "30-34", null));
        await using var fake = new RawReader();
        var reader = await Connect(rt, fake, rt.MainFinish!.Id);
        try
        {
            Assert.False(rt.CanResetAnyRace);   // başlamış yarış yok
            rt.SelectStartTarget(T(races[0]), "test");
            rt.SelectStartTarget(T(races[1]), "test");
            var first = rt.GiveRaceStart("test");
            await Task.Delay(300);
            await fake.TagsAsync("058000000101", 1, () => DateTime.Now);   // 10K start halısı (deneme 1)
            await fake.TagsAsync("058000000201", 1, () => DateTime.Now);   // 5K start halısı
            await Task.Delay(2300);
            await fake.TagsAsync("058000000101", 1, () => DateTime.Now);   // 10K finish (deneme 1)
            await fake.TagsAsync("058000000201", 1, () => DateTime.Now);   // 5K finish
            await K.WaitUntil(() => { rt.RecalculateNow(); return rt.Engine.GetResult(a10.Id)?.GunTime is not null && rt.Engine.GetResult(a5.Id)?.GunTime is not null; }, "finişler");
            long tagReads = reader.TagReads;
            var five = rt.Engine.GetResult(a5.Id)!;

            Assert.True(rt.CanResetAnyRace);
            var preview = rt.PreviewRaceReset();
            Assert.Equal(2, preview.Items.Count);
            var item = preview.Items.Single(i => i.RaceId == races[1].Id);
            Assert.Equal((1, 1, first.GunTime), (item.Started, item.Finished, item.Gun));

            // Pencere açıkken durum değişti → hiçbir şey yazılmaz.
            var stale = rt.ResetRaces([races[1].Id], "test", "eski-parmak-izi");
            Assert.False(stale.Done);
            Assert.True(stale.Changed);
            Assert.Equal(first.GunTime, Gun(rt, races[1]));

            var sub = rt.PreviewRaceReset([races[1].Id]);
            var done = rt.ResetRaces([races[1].Id], "test", sub.Fingerprint);
            Assert.True(done.Done, done.Message);
            rt.RecalculateNow();

            // 10K başlamamış durumda: resmi start yok, sonuç alanları boş, sayaçlar sıfır, deneme 2 (geçmişte eski start).
            Assert.Null(Gun(rt, races[1]));
            var r10 = rt.Engine.GetResult(a10.Id)!;
            Assert.Equal(AthleteStatus.Registered, r10.Status);
            Assert.Null(r10.GunTime);
            Assert.Null(r10.MatTime);
            Assert.Null(r10.OverallRank);
            var attempt = rt.AttemptOf(races[1].Id);
            Assert.Equal(2, attempt.Attempt);
            Assert.Equal(first.GunTime, attempt.History.Single().Gun);
            // Diğer mesafe etkilenmedi.
            Assert.Equal(first.GunTime, Gun(rt, races[0]));
            Assert.Equal(five.GunTime, rt.Engine.GetResult(a5.Id)!.GunTime);
            // Sporcu, chip, ham okuma ve reader bağlantısı korundu.
            Assert.Equal("058000000101", rt.Engine.GetAthlete(a10.Id)!.ChipId);
            Assert.NotEmpty(rt.Engine.GetCrossings(a10.Id));   // ham geçmiş bellekte de duruyor (yalnızca sonuca girmez)
            Assert.Equal(tagReads, reader.TagReads);
            Assert.Equal(ConnectionState.Connected, reader.State);
            Assert.True(rt.IsStartPrepared(T(races[1])));      // yeşil reader: yeniden START için bekliyor (turuncu)

            // Yeni START: yalnızca yeni okumalar sonuca girer.
            await Task.Delay(50);
            var second = rt.GiveRaceStart("test");
            Assert.True(second.GunTime > first.GunTime);
            await K.WaitUntil(() => { rt.RecalculateNow(); return rt.Engine.GetResult(a10.Id)?.Status == AthleteStatus.Registered; }, "eski okumalar yeni denemeye girmez");
            await Task.Delay(300);
            await fake.TagsAsync("058000000101", 1, () => DateTime.Now);   // start halısı (deneme 2)
            await Task.Delay(2300);
            await fake.TagsAsync("058000000101", 1, () => DateTime.Now);   // finish (deneme 2)
            await K.WaitUntil(() => { rt.RecalculateNow(); return rt.Engine.GetResult(a10.Id)?.GunTime is not null; }, "yeni finiş");
            var fresh = rt.Engine.GetResult(a10.Id)!;
            Assert.True(fresh.FinishTime > second.GunTime);
            Assert.True(fresh.GunTime < TimeSpan.FromSeconds(10));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    [Fact]
    public async Task Sifirlama_kalicidir_ve_sonraki_fiziksel_start_eski_zaman_damgasini_kabul_etmez()
    {
        using var dir = new TempDir();
        int raceId;
        DateTime cutoff;
        await using (var rt = K.NewRace(dir))
        {
            var races = K.SharedRaces(rt);
            raceId = races[0].Id;
            var athlete = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ayşe", "Yılmaz", raceId, "TUR", "", "K", "30-34", null));
            await using var fake = new RawReader();
            await Connect(rt, fake, rt.MainFinish!.Id);
            try
            {
                rt.SelectStartTarget(T(races[0]), "test");
                var ev = await Press(rt, fake, DateTime.Now.AddMilliseconds(-200));
                Assert.True(ev.Accepted, ev.Reason);
                var sub = rt.PreviewRaceReset([raceId]);
                Assert.True(rt.ResetRaces([raceId], "test", sub.Fingerprint).Done);
                cutoff = rt.AttemptOf(raceId).Cutoff!.Value;
                Assert.True(rt.IsStartPrepared(T(races[0])));

                // Sıfırlamadan önceki ana ait (taze ama kesimden eski) zaman damgası yeni denemeyi başlatmaz.
                await Task.Delay(3100);
                var old = await Press(rt, fake, cutoff.AddSeconds(-1));
                Assert.False(old.Accepted);
                Assert.Null(Gun(rt, races[0]));

                // Sıfırlamadan sonra fiziksel START ile yeniden başlar.
                await Task.Delay(3100);
                var again = await Press(rt, fake, DateTime.Now.AddMilliseconds(-100));
                Assert.True(again.Accepted, again.Reason);
                Assert.Equal(again.Gun, Gun(rt, races[0]));
                Assert.Equal(2, rt.AttemptOf(raceId).Attempt);
            }
            finally
            {
                await rt.DisconnectAllAsync();
            }
        }
        // Yeniden açılışta kesim zamanı korunur (eski deneme okumaları sonuca girmez).
        await using var reopened = EventRuntime.Open(dir.File(RaceFolder.DbFileName), new AppLog(dir.File("log2")), new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        Assert.Equal(cutoff, reopened.AttemptOf(raceId).Cutoff);
        Assert.Equal(cutoff, reopened.Engine.GetReadCutoff(raceId));
    }

    [Fact]
    public async Task Merkeze_bekleyen_sifirlama_deneme_numarasiyla_kaydedilir()
    {
        using var dir = new TempDir();
        await using var rt = K.NewRace(dir);
        var races = K.SharedRaces(rt);
        rt.Db.SetSetting("central_race_uid", "8d6c0a1e-2b3f-4c5d-9e8f-001122334455");
        await using var fake = new RawReader();
        await Connect(rt, fake, rt.MainFinish!.Id);
        try
        {
            rt.SelectStartTarget(T(races[2]), "test");
            rt.GiveRaceStart("test");
            Assert.Equal(1, rt.CentralOfficialStarts().Single().Attempt);
            var sub = rt.PreviewRaceReset([races[2].Id]);
            rt.ResetRaces([races[2].Id], "test", sub.Fingerprint);
            var pending = rt.CentralPendingResets().Single();
            Assert.Equal(($"8d6c0a1e-2b3f-4c5d-9e8f-001122334455/d{races[2].Id}", 2), (pending.DistanceUid, pending.Attempt));
            Assert.Empty(rt.CentralOfficialStarts());
            rt.MarkCentralResetsSent([pending]);
            Assert.Empty(rt.CentralPendingResets());
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }
}
