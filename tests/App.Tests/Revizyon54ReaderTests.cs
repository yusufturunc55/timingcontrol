using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 54: doğrudan reader bağlantısı (ana makine), ortak Start / Finish'in ana makineye atanması, ortak durum ışığı (kırmızı / turuncu / yeşil),
/// referans saat (NTP) hesabı, reader kaldırma ve doğrulanmamış cihaz komutlarının (temizleme / saat ayarı) UYGULANMAMASI.
/// Bağlantı testleri yerel bir TCP dinleyicisine (127.0.0.1) yapılır; gerçek IPICO cihazı YOKTUR. Diğer reader adresleri belgeleme aralığından.
/// </summary>
public class Revizyon54ReaderTests
{
    private static readonly DateTime Gun = new(2027, 5, 9, 9, 0, 0);

    private static RuntimeOptions Options() => new() { FolderServices = false, AutoReconnect = false };

    private static EventRuntime NewRace(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R54 Test", DataClass.Real, new AppLog(dir.File("log")), Options());
        rt.SaveRaceInfo("R54 Test", Gun.Date, "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;   // testte bilgisayar saat dilimi referans (saat dilimi farkı ayrı test edilir)
        return rt;
    }

    private static Race[] SharedRaces(EventRuntime rt)
    {
        Race[] races = [rt.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 600)), rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 600)), rt.SaveRace(new Race(0, "21K", 0, 21000, 3, null, 600))];
        foreach (var r in races) rt.SetSharedStartFinish(r.Id, true);
        return races;
    }

    private static async Task WaitUntil(Func<bool> condition, string what, int ms = 10000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Beklenen durum oluşmadı: " + what);
            await Task.Delay(25);
        }
    }

    /// <summary>Yerel test "reader"ı: bağlantıyı kabul eder, istenince IPICO chip satırları gönderir (reader'dan veri ALMAZ).</summary>
    private sealed class FakeReader : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private TcpClient? _client;

        public FakeReader() => _listener.Start();

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptAsync() => _client = await _listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));

        public async Task SendAsync(string chip, int count, Func<DateTime> readerTime)
        {
            var stream = _client!.GetStream();
            for (int i = 0; i < count; i++)
            {
                byte[] line = Encoding.ASCII.GetBytes(IpicoLineBuilder.BuildTagLine(1, chip, 0, 0, readerTime()) + "\r\n");
                await stream.WriteAsync(line);
                await Task.Delay(15);
            }
        }

        public ValueTask DisposeAsync()
        {
            _client?.Dispose();
            _listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Sahte referans zaman kaynağı (ağ yok): verilen bilgisayar saati farkı ve gecikme, ya da hata.</summary>
    private sealed class FakeTime(TimeSpan pcOffset, TimeSpan roundTrip, Exception? fail = null) : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            fail is not null ? Task.FromException<ReferenceSample>(fail) : Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, pcOffset, roundTrip, 1));
    }

    private static async Task<ReferenceClock> Reference(TimeSpan pcOffset, TimeSpan? roundTrip = null)
    {
        var clock = new ReferenceClock(new FakeTime(pcOffset, roundTrip ?? TimeSpan.FromMilliseconds(20)), ["test.ntp"]);
        Assert.True(await clock.RefreshAsync());
        return clock;
    }

    // ===================================================================== 1) ortak Start / Finish → ana makine

    [Fact]
    public async Task Ortak_start_finish_ana_makineye_baglanir_reader_secimi_kurulumu_engellemez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        int main = rt.MainFinish!.Id;

        Assert.True(rt.IsMainDirectPoint(main));
        Assert.Equal(main, rt.DefaultReaderPointId());
        // Reader kaydı yokken kurulum sorunu YOK (bilgisayar / reader seçimi istenmez) — hazırlıkta uyarı olarak görünür.
        Assert.Empty(rt.GetDeviceTree().AllProblems());
        Assert.All(rt.GetDeviceTree().Races, r => Assert.True(r.Points.Single(p => p.Point.Id == main).MainDirect));
        var readersStep = rt.GetSetupSummary().Items.Single(i => i.Step == SetupStep.Readers);
        Assert.Equal(SetupStatus.Warning, readersStep.Status);
        Assert.Contains("Reader Ekle", readersStep.Detail);
        var checks = await rt.TestSetupConnectionsAsync(TimeSpan.FromSeconds(1));
        Assert.Contains(checks, c => c.Name.StartsWith("Ortak Start / Finish", StringComparison.Ordinal) && !c.Verified && c.Light == ReaderLightColor.Red);
        // Her mesafede Start (0 m) + Finish satırı, tek Start.
        Assert.All(races, r =>
        {
            var rows = rt.GetCourseRows(r.Id);
            Assert.Equal(PointKind.Start, rows[0].Role);
            Assert.Equal(PointKind.Finish, rows[^1].Role);
            Assert.Single(rows, x => x.Role == PointKind.Start);
        });
    }

    [Fact]
    public async Task Uzak_finish_ve_ayri_noktalar_bagimsiz_cihaz_atamasini_korur()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var race = rt.SaveRace(new Race(0, "15K", 0, 15000, 1, null, 600));
        // Uzak (ek) Finish noktası: ana makinenin değil — bilgisayar / reader seçimi gerekir (eski kural).
        var remote = rt.SavePoint(new TimingPoint(0, "Uzak Finish", PointKind.Finish, rt.Engine.Points.Max(p => p.SortOrder) + 1, 0));
        rt.SaveCourse(race.Id, [new CourseEditItem(remote.Id, remote.Name, PointKind.Finish, 15000)]);
        rt.SetSharedStartFinish(race.Id, true);
        Assert.False(rt.IsMainDirectPoint(remote.Id));
        Assert.Contains(rt.GetDeviceTree().AllProblems(), p => p.StartsWith("Uzak Finish", StringComparison.Ordinal));

        // Ayrı Start / Finish yarışında TP'nin bağımsız saha bilgisayarı korunur; ana Finish ortak değilse ana makine kuralı uygulanmaz.
        var other = rt.SaveRace(new Race(0, "10K", 0, 10000, 2, null, 0));
        Assert.False(rt.IsMainDirectPoint(rt.MainFinish!.Id));
        var tp = rt.SavePoint(new TimingPoint(0, "KM5", PointKind.Checkpoint, 2, 0));
        rt.SaveCourse(other.Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 5000), new CourseEditItem(rt.MainFinish.Id, rt.MainFinish.Name, PointKind.Finish, 10000)]);
        var pc = rt.AddComputerAtPoint("KM5-PC", "192.0.2.30", ComputerRole.Field, tp.Id);
        rt.AddReaderAt(pc.Id, tp.Id, "KM5 R01", "192.0.2.110", 10000);
        Assert.DoesNotContain(rt.GetDeviceTree().AllProblems(), p => p.StartsWith("KM5", StringComparison.Ordinal));
    }

    // ===================================================================== 2) Reader Ekle (IP ile doğrudan)

    [Fact]
    public async Task Reader_ekle_ip_ile_baglanir_birden_cok_reader_mukerrer_kayit_yok()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        int main = rt.MainFinish!.Id;
        await using var a = new FakeReader();
        await using var b = new FakeReader();
        try
        {
            var first = rt.AddDirectReader("127.0.0.1", a.Port, main);
            Assert.True(first.Created);
            Assert.Equal("", first.Reader.Config.ComputerName);              // ana makine (bilgisayar adı sorulmadı)
            await a.AcceptAsync();
            await WaitUntil(() => first.Reader.State == ConnectionState.Connected, "ilk reader bağlandı");

            // Aynı IP:port aynı noktaya ikinci kez → aynı kayıt (mükerrer kayıt / bağlantı yok).
            var again = rt.AddDirectReader("127.0.0.1", a.Port, main);
            Assert.False(again.Created);
            Assert.Equal(first.Reader.Config.Id, again.Reader.Config.Id);
            Assert.Single(rt.Readers);

            // Ana makineye ikinci reader.
            var second = rt.AddDirectReader("127.0.0.1", b.Port, main);
            Assert.True(second.Created);
            await b.AcceptAsync();
            await WaitUntil(() => second.Reader.State == ConnectionState.Connected, "ikinci reader bağlandı");
            Assert.Equal(2, rt.CardReaders().Count);                         // fiziksel reader başına tek kart (3 mesafe kullansa da)
            Assert.Equal(races.Select(r => r.Name).Order(), rt.RacesUsingPoint(main).Order());

            // Aynı cihaz başka noktaya eklenemez.
            var tp = rt.SavePoint(new TimingPoint(0, "TP 3000", PointKind.Checkpoint, 2, 0));
            rt.SaveCourse(races[0].Id, [new CourseEditItem(tp.Id, tp.Name, PointKind.Checkpoint, 3000), new CourseEditItem(main, rt.MainFinish.Name, PointKind.Finish, 5000)]);
            Assert.Throws<ArgumentException>(() => rt.AddDirectReader("127.0.0.1", a.Port, tp.Id));
            Assert.Throws<ArgumentException>(() => rt.AddDirectReader("reader-adi", a.Port, main));    // IP değil

            // TP'ye ana makine üzerinden reader: ana makine kayıtlı bilgisayar olarak noktaya bağlanır, kurulum sorunu yok.
            var tpReader = rt.AddDirectReader("192.0.2.60", 10000, tp.Id, connect: false);
            Assert.Equal(EventRuntime.MainMachineName, tpReader.Reader.Config.ComputerName);
            Assert.Empty(rt.GetDeviceTree().AllProblems());
            Assert.Equal(3, rt.Readers.Count);
            Assert.Contains(rt.ReaderPointChoices(), c => c.PointId == main && c.SharedStartFinish && c.Text.StartsWith("Ortak Start / Finish", StringComparison.Ordinal));
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    // ===================================================================== 3) durum ışığı

    [Fact]
    public async Task Isik_kirmizi_turuncu_yesil_gecisleri_gercek_okumadan()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        SharedRaces(rt);
        await using var fake = new FakeReader();
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, rt.MainFinish!.Id, connect: false).Reader;
        Assert.Equal(ReaderLightColor.Red, rt.GetReaderLight(reader).Color);                // bağlantı yok
        try
        {
            rt.Connect(reader.Config.Id);
            await fake.AcceptAsync();
            await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            // Bağlı ama saat ölçülmedi / referans yok → turuncu (bağlantı tek başına yeşil DEĞİL).
            Assert.Equal(ReaderLightColor.Orange, rt.GetReaderLight(reader).Color);

            await fake.SendAsync("058000000101", 8, () => DateTime.Now);
            await WaitUntil(() => reader.TagReads >= 8, "okumalar işlendi");
            Assert.Equal(ReaderLightColor.Orange, rt.GetReaderLight(reader).Color);            // referans saat yok (internet yok gibi)
            Assert.Contains("referans", rt.GetReaderLight(reader).Detail, StringComparison.OrdinalIgnoreCase);

            rt.ReferenceClock = await Reference(TimeSpan.Zero);
            var green = rt.GetReaderLight(reader);
            Assert.Equal(ReaderLightColor.Green, green.Color);
            var clock = rt.GetReaderClock(reader);
            Assert.True(clock.Verified);
            Assert.True(clock.Drift!.Value.Duration() < TimeSpan.FromMilliseconds(300));

            // Bilgisayar saati referanstan 2 sn ileride → reader da 2 sn ileride: turuncu, neden yazılı.
            rt.ReferenceClock = await Reference(TimeSpan.FromSeconds(2));
            var orange = rt.GetReaderLight(reader);
            Assert.Equal(ReaderLightColor.Orange, orange.Color);
            Assert.Contains("aşıyor", orange.Detail);
            // Tolerans ayardan büyütülünce yeşil.
            rt.ClockTolerance = TimeSpan.FromSeconds(3);
            Assert.Equal(ReaderLightColor.Green, rt.GetReaderLight(reader).Color);

            long raw = rt.Db.RawCount;
            await rt.DisconnectAsync(reader.Config.Id);
            Assert.Equal(ReaderLightColor.Red, rt.GetReaderLight(reader).Color);
            Assert.Equal(raw, rt.Db.RawCount);                                                 // bağlantı kesilince okumalar korunur
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }
    }

    // ===================================================================== 4) saat hesabı ve NTP

    [Fact]
    public void Saat_hesabi_saat_dilimini_gercek_sapmadan_ayirir_belirsizligi_katar()
    {
        var reference = new ReferenceSample("ntp", DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(40), 1);
        var tol = TimeSpan.FromMilliseconds(500);
        var zero = TimeSpan.Zero;
        var now = DateTime.UtcNow;

        var ok = ReaderClockMath.Compute(TimeSpan.FromMilliseconds(120), 10, reference, "", zero, zero, tol, now);
        Assert.True(ok.Verified);
        Assert.Equal(TimeSpan.FromMilliseconds(120), ok.Drift);
        Assert.Equal(TimeSpan.FromMilliseconds(30), ok.Uncertainty);                 // 40/2 + 10 ms çözünürlük

        // Reader 3 saat ileri (UTC'de çalışıyor): saat dilimi farkı, sapma ayrı; yeşil değil.
        var zone = ReaderClockMath.Compute(TimeSpan.FromHours(3) + TimeSpan.FromMilliseconds(120), 10, reference, "", zero, zero, tol, now);
        Assert.False(zone.Verified);
        Assert.Equal(TimeSpan.FromHours(3), zone.ZoneShift);
        Assert.Equal(TimeSpan.FromMilliseconds(120), zone.Drift);
        Assert.Contains("saat dilimi", zone.Reason);

        // Bilgisayar saat dilimi referanstan farklı (bilgisayar UTC, referans Türkiye; reader Türkiye saatinde): fark yok.
        var pcUtc = ReaderClockMath.Compute(TimeSpan.FromHours(3), 10, reference, "", zero, TimeSpan.FromHours(3), tol, now);
        Assert.True(pcUtc.Verified);

        // Belirsizlik dahil tolerans aşımı.
        Assert.False(ReaderClockMath.Compute(TimeSpan.FromMilliseconds(480), 10, reference, "", zero, zero, tol, now).Verified);
        // 7 dakikalık gerçek sapma saat dilimi sayılmaz.
        Assert.Equal(TimeSpan.Zero, ReaderClockMath.SplitZone(TimeSpan.FromMinutes(7)).Zone);
        // Referans yok / reader ölçülmedi → doğrulanmadı.
        Assert.False(ReaderClockMath.Compute(TimeSpan.FromMilliseconds(5), 10, null, "yok", zero, zero, tol, now).Verified);
        Assert.False(ReaderClockMath.Compute(null, 2, reference, "", zero, zero, tol, now).Verified);
    }

    [Fact]
    public void Sntp_yaniti_dogrulanir_ve_fark_hesaplanir()
    {
        var t1 = new DateTime(2027, 5, 9, 6, 0, 0, DateTimeKind.Utc);
        var request = new byte[48];
        request[0] = 0x23;
        SntpTimeSource.WriteTimestamp(request.AsSpan(40), t1);
        // Sunucu saati istemciden 250 ms ileride; tek yön gecikme 10 ms, sunucu işlem süresi 1 ms.
        var t2 = t1 + TimeSpan.FromMilliseconds(260);
        var t3 = t2 + TimeSpan.FromMilliseconds(1);
        var t4 = t1 + TimeSpan.FromMilliseconds(21);
        byte[] Reply(byte first, byte stratum, bool sameOrigin)
        {
            var r = new byte[48];
            r[0] = first;
            r[1] = stratum;
            request.AsSpan(40, 8).CopyTo(r.AsSpan(24));
            if (!sameOrigin) r[31] ^= 0xFF;
            SntpTimeSource.WriteTimestamp(r.AsSpan(32), t2);
            SntpTimeSource.WriteTimestamp(r.AsSpan(40), t3);
            return r;
        }
        var s = SntpTimeSource.Parse("ntp", request, Reply(0x24, 1, true), t1, t4);
        Assert.InRange(s.PcOffset.TotalMilliseconds, -251, -249);                     // bilgisayar 250 ms geride
        Assert.InRange(s.RoundTrip.TotalMilliseconds, 19, 21);
        Assert.Throws<InvalidDataException>(() => SntpTimeSource.Parse("ntp", request, Reply(0x24, 1, false), t1, t4));   // başka isteğin yanıtı
        Assert.Throws<InvalidDataException>(() => SntpTimeSource.Parse("ntp", request, Reply(0xE4, 1, true), t1, t4));   // LI = 3 eşitlenmemiş
        Assert.Throws<InvalidDataException>(() => SntpTimeSource.Parse("ntp", request, Reply(0x24, 0, true), t1, t4));   // stratum 0
        Assert.Throws<InvalidDataException>(() => SntpTimeSource.Parse("ntp", request, Reply(0x23, 1, true), t1, t4));   // sunucu kipi değil
    }

    [Fact]
    public async Task Internet_yoksa_referans_dogrulanmaz_ve_suresi_dolar()
    {
        var offline = new ReferenceClock(new FakeTime(TimeSpan.Zero, TimeSpan.Zero, new SocketException((int)SocketError.NetworkUnreachable)), ReferenceClock.DefaultServers);
        Assert.False(await offline.RefreshAsync());
        Assert.False(offline.IsVerified);
        Assert.Contains("doğrulanamadı", offline.StatusText);

        var now = new DateTime(2027, 5, 9, 6, 0, 0, DateTimeKind.Utc);
        var clock = new ReferenceClock(new FakeTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(10)), ["ntp"], () => now);
        Assert.True(await clock.RefreshAsync());
        Assert.True(clock.IsVerified);
        now = now.AddMinutes(31);
        Assert.False(clock.IsVerified);                                                // eski ölçüm doğrulanmış sayılmaz
        var slow = new ReferenceClock(new FakeTime(TimeSpan.Zero, TimeSpan.FromSeconds(3)), ["ntp"]);
        Assert.False(await slow.RefreshAsync());                                        // belirsizlik çok büyük
    }

    // ===================================================================== 5) Sil / Temizle / Zamanı Eşitle — veri güvenliği

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Reader_sil_ham_okumalari_ve_gecisleri_korur_yeniden_eklemede_ayni_kayit()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        var races = SharedRaces(rt);
        var athlete = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Ad", "Soyad", races[0].Id, "TUR", "", "E", "30-34", null));
        await using var fake = new FakeReader();
        var reader = rt.AddDirectReader("127.0.0.1", fake.Port, rt.MainFinish!.Id).Reader;
        try
        {
            await fake.AcceptAsync();
            await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            await fake.SendAsync(athlete.ChipId, 3, () => DateTime.Now);
            await WaitUntil(() => reader.TagReads >= 3, "okumalar işlendi");
            long raw = rt.Db.RawCount;
            int crossings = rt.Engine.GetCrossings(athlete.Id).Count;
            Assert.True(raw >= 3 && crossings > 0);

            var impact = rt.GetReaderRemovalImpact(reader.Config.Id);
            Assert.Equal(races.Select(r => r.Name).Order(), impact.Races.Order());
            Assert.True(impact.RawReads >= 3 && impact.Connected);

            await rt.RemoveReaderFromRaceAsync(reader.Config.Id);
            Assert.Equal(raw, rt.Db.RawCount);                                         // ham okumalar silinmedi
            Assert.Equal(crossings, rt.Engine.GetCrossings(athlete.Id).Count);        // geçişler / sonuç değişmedi
            Assert.Contains(rt.Readers, r => r.Config.Id == reader.Config.Id && !r.Config.Enabled);   // kayıt korunur (okumaların noktası)
            Assert.True(rt.IsRemovedReader(reader.Config.Id));
            Assert.Empty(rt.CardReaders());
            rt.Connect(reader.Config.Id);
            Assert.False(reader.HasSession);                                           // kaldırılmış reader bağlanmaz

            // Aynı IP ile yeniden ekleme: aynı kayıt etkinleşir (mükerrer kayıt yok).
            var back = rt.AddDirectReader("127.0.0.1", fake.Port, rt.MainFinish.Id, connect: false);
            Assert.False(back.Created);
            Assert.Equal(reader.Config.Id, back.Reader.Config.Id);
            Assert.False(rt.IsRemovedReader(reader.Config.Id));
            Assert.Single(rt.Readers);
        }
        finally
        {
            await rt.DisconnectAllAsync();
        }

        // Okuması olmayan reader kaldırılınca kaydı silinir.
        var empty = rt.AddDirectReader("192.0.2.70", 10000, rt.MainFinish.Id, connect: false).Reader;
        await rt.RemoveReaderFromRaceAsync(empty.Config.Id);
        Assert.DoesNotContain(rt.Readers, r => r.Config.Id == empty.Config.Id);
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Temizle_komut_gondermez_zamani_esitle_ulasilamayan_readerda_basarili_gostermez()
    {
        using var dir = new TempDir();
        var rt = NewRace(dir);
        try
        {
            SharedRaces(rt);
            var reader = rt.AddDirectReader("192.0.2.80", 10000, rt.MainFinish!.Id, connect: false).Reader;
            long raw = rt.Db.RawCount;

            Assert.False(EventRuntime.ReaderCommands.ClearSupported);
            Assert.True(EventRuntime.ReaderCommands.SetClockSupported);   // Revizyon 63: belgelenmiş getdate / setdate
            var clear = rt.ClearReaderMemory(reader.Config.Id);
            Assert.False(clear.Done);
            Assert.Contains("gönderilmez", clear.Message);
            // Revizyon 63: belgeleme adresindeki (ulaşılamayan) reader — NTP referansı yok → komut gönderilmez, başarılı gösterilmez.
            var sync = await rt.SyncReaderClockAsync(reader.Config.Id, "test");
            Assert.False(sync.Done);
            Assert.Equal(raw, rt.Db.RawCount);
        }
        finally
        {
            await rt.DisposeAsync();
        }
        string log = string.Concat(Directory.GetFiles(dir.File("log")).Select(File.ReadAllText));   // AppLog günlük klasörü
        Assert.Contains("Reader'ı Temizle istendi", log);
        Assert.Contains("Zamanı Eşitle:", log);
        Assert.Contains("UYGULANMADI", log);
    }

    [Fact]
    public async Task Ayarlar_bilgileri_desteklenmeyen_ayari_calisiyor_gostermez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir);
        SharedRaces(rt);
        var reader = rt.AddDirectReader("192.0.2.90", 10000, rt.MainFinish!.Id, connect: false).Reader;
        var details = rt.GetReaderDetails(reader).ToDictionary(x => x.Label, x => x.Value);
        Assert.Equal("192.0.2.90", details["IP adresi"]);
        Assert.Equal(EventRuntime.MainMachineName, details["Bağlı olduğu bilgisayar"]);
        Assert.Contains("Ortak Start / Finish", details["Ölçüm noktası"]);
        Assert.Contains("5K", details["Kullanan mesafeler"]);
        Assert.Contains("ölçülmedi", details["Reader saati"]);
        Assert.Contains("belgelenmemiş", details["Cihaz / firmware"]);   // Revizyon 63: model / firmware uydurulmaz
    }
}
