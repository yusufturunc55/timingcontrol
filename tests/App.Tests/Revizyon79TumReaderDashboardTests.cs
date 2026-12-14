using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 79: Tüm Reader Dashboard verisi (<see cref="EventRuntime.GetReaderDashboard"/>) — reader sayısı yarıştan (1 / 5 / 10 / 20 / 25),
/// READER RENK STANDARDI, canlı bağlantı ve kesinti, uzak (Agent) reader, dosya kaynağının canlı gösterilmemesi, Zamanı Eşitle koşulları, son 1 dakika
/// sayacı, kart yerleşimi ve dashboard'un yeni bağlantı açmaması / veri toplamayı etkilememesi. SENTETİK yarış (gerçek yarış verisi yok).
/// </summary>
public class Revizyon79TumReaderDashboardTests
{
    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static EventRuntime NewRace(TempDir dir, int readers, string? computer = null)
    {
        var rt = TestEvents.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 79 Test", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        for (int i = 0; i < readers; i++)
        {
            // Belgelenmiş test adresi (192.0.2.0/24); bağlanılmaz. Her reader ayrı port (aynı bilgisayarda aynı IP:port reddedilir).
            rt.SaveReader(new ReaderConfig(0, $"R{i + 1:00}", "192.0.2.50", 10000 + i, rt.MainFinish!.Id, false) { ComputerName = computer ?? "" });
        }
        return rt;
    }

    private static async Task WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException("Zaman aşımı: " + what);
            await Task.Delay(15);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(25)]
    public async Task Kart_sayisi_yaris_yapilandirmasindan_gelir_ve_ozet_tutarlidir(int count)
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, count);
        var snap = rt.GetReaderDashboard(new ReaderRateTracker());
        Assert.Equal(count, snap.Cards.Count);
        Assert.Equal(rt.Readers.Select(r => r.Config.Id), snap.Cards.Select(c => c.ReaderId));
        var s = snap.Summary;
        Assert.Equal(count, s.Total);
        Assert.Equal(count, s.Connected + s.NotConnected);
        Assert.Equal(s.Connected, s.Ready + s.NeedsSync);
        // Bağlantı yok → hepsi SİYAH, Zamanı Eşitle görünmez, aktarım değerleri uydurulmaz.
        Assert.All(snap.Cards, c =>
        {
            Assert.Equal(ReaderLightColor.Black, c.Light.Color);
            Assert.False(c.LocallyConnected);
            Assert.False(c.CanSync);
            Assert.Null(c.Transferred);
            Assert.Null(c.PendingTransfer);
            Assert.Equal(ReaderCardOrigin.MainMachine, c.Origin);
            Assert.Equal("192.0.2.50", c.Ip);
            Assert.Equal(EventRuntime.MainMachineName, c.ComputerName);
            Assert.Null(c.ReaderClockNow);                                  // ölçülmemiş saat gösterilmez
        });
        Assert.Equal(count, s.NotConnected);
        Assert.Null(s.PendingTransfer);
    }

    [Fact]
    public async Task Dosya_kaynagi_ve_kaldirilmis_reader_canli_kart_olarak_gosterilmez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, 3);
        rt.SaveReader(new ReaderConfig(0, "Eski dosya", "0.0.0.0", 10000, rt.MainFinish!.Id, false) { DeviceId = EventRuntime.SourceReaderPrefix + "x.txt#R01" });
        var removed = rt.Readers.First(r => r.Config.Name == "R03");
        await rt.RemoveReaderFromRaceAsync(removed.Config.Id);
        var snap = rt.GetReaderDashboard(new ReaderRateTracker());
        Assert.DoesNotContain(snap.Cards, c => c.Name == "Eski dosya");
        Assert.DoesNotContain(snap.Cards, c => c.ReaderId == removed.Config.Id);
        Assert.Equal(1, snap.Summary.FileSources);
        Assert.True(snap.Cards.Count <= 2);
    }

    [Fact]
    public async Task Uzak_agent_reader_merkez_rengini_alir_sayaci_uydurulmaz_ve_uzaktan_esitlenmez()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, 0);
        var cp = rt.SavePoint(new TimingPoint(0, "5 KM", PointKind.Checkpoint, 1, 5000));
        var remote = rt.SaveReader(new ReaderConfig(0, "Saha 5K", "192.0.2.60", 10100, cp.Id, false)
        {
            ComputerName = "SAHA-PC-05", DeviceId = DeviceInventory.CentralPrefix + "11111111-2222-3333-4444-555555555555",
        });
        var card = Assert.Single(rt.GetReaderDashboard(new ReaderRateTracker()).Cards);
        Assert.Equal(ReaderCardOrigin.FieldAgent, card.Origin);
        Assert.Equal("SAHA-PC-05", card.ComputerName);
        Assert.Equal(ReaderLightColor.Black, card.Light.Color);   // merkezden güncel bilgi yok → siyah
        Assert.Null(card.TotalReads);                              // Agent chip verisini bu bilgisayara aktarmıyor: 0 değil "bilinmiyor"
        Assert.Null(card.ReadsLastMinute);
        Assert.Equal("—", card.ClockText);

        rt.RemoteReaderStatus = _ => new ReaderLight(ReaderLightColor.Red, "Bağlı", "Agent bildirdi: saat doğrulanmadı");
        card = Assert.Single(rt.GetReaderDashboard(new ReaderRateTracker()).Cards);
        Assert.Equal(ReaderLightColor.Red, card.Light.Color);
        Assert.False(card.CanSync);                                // bu bilgisayar bağlı değil → uzaktan eşitleme yok
        Assert.Contains("uzaktan", card.SyncBlocker, StringComparison.Ordinal);
        var summary = rt.GetReaderDashboard(new ReaderRateTracker()).Summary;
        Assert.Equal((1, 1, 0, 0), (summary.Connected, summary.NeedsSync, summary.Ready, summary.NotConnected));

        rt.RemoteReaderStatus = _ => new ReaderLight(ReaderLightColor.Green, "Online", "Agent bildirdi: saat eşit");
        card = Assert.Single(rt.GetReaderDashboard(new ReaderRateTracker()).Cards);
        Assert.Equal(ReaderLightColor.Green, card.Light.Color);
        Assert.Equal(1, rt.GetReaderDashboard(new ReaderRateTracker()).Summary.Ready);
        Assert.Equal(remote.Config.Id, card.ReaderId);
    }

    [Fact]
    public async Task Canli_baglanti_kirmizi_okumalar_sayilir_kesintide_siyah_ve_dashboard_yeni_baglanti_acmaz()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, 0);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int accepted = 0;
        TcpClient? client = null;
        try
        {
            var reader = rt.AddDirectReader("127.0.0.1", port, rt.MainFinish!.Id, connect: false).Reader;
            rt.Connect(reader.Config.Id);
            client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            accepted++;
            await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            var rates = new ReaderRateTracker();
            var card = Assert.Single(rt.GetReaderDashboard(rates).Cards);
            Assert.True(card.LocallyConnected);
            Assert.Equal(ReaderLightColor.Red, card.Light.Color);   // bağlı ama saat doğrulanmadı (NTP yok)
            Assert.False(card.CanSync);                              // NTP yok → eşitleme düğmesi yok
            Assert.Contains("NTP", card.SyncBlocker, StringComparison.Ordinal);

            var stream = client.GetStream();
            for (int i = 0; i < 6; i++)
            {
                byte[] line = Encoding.ASCII.GetBytes(IpicoLineBuilder.BuildTagLine(1, "058000000101", 0, 0, DateTime.Now) + "\r\n");
                await stream.WriteAsync(line);
                await Task.Delay(15);
            }
            await WaitUntil(() => reader.TagReads >= 6, "okumalar işlendi");
            long raw = rt.Db.RawCount;
            card = Assert.Single(rt.GetReaderDashboard(rates).Cards);
            Assert.Equal(reader.TagReads, card.TotalReads);
            Assert.Equal("058000000101", card.LastChip);
            Assert.NotNull(card.LastChipReaderTime);
            Assert.Equal(6, card.ReadsLastMinute);
            Assert.Equal(6, rt.GetReaderDashboard(rates).Summary.TotalReads);

            // Dashboard'u defalarca okumak yeni TCP bağlantısı açmaz, ham veriyi değiştirmez.
            for (int i = 0; i < 50; i++) rt.GetReaderDashboard(rates);
            await Task.Delay(200);
            Assert.False(listener.Pending());
            Assert.Equal(1, accepted);
            Assert.Equal(raw, rt.Db.RawCount);

            await rt.DisconnectAsync(reader.Config.Id);
            card = Assert.Single(rt.GetReaderDashboard(rates).Cards);
            Assert.Equal(ReaderLightColor.Black, card.Light.Color);
            Assert.False(card.LocallyConnected);
            Assert.Equal(6, card.TotalReads);                         // kesintide okumalar korunur
        }
        finally
        {
            await rt.DisconnectAllAsync();
            client?.Dispose();
            listener.Stop();
        }
    }

    [Fact]
    public async Task Zamani_esitle_yalnizca_kirmizi_bagli_ve_yaris_guvenligi_izin_verdiginde()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, 0);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient? client = null;
        try
        {
            var reader = rt.AddDirectReader("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, rt.MainFinish!.Id, connect: false).Reader;
            rt.Connect(reader.Config.Id);
            client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await WaitUntil(() => reader.State == ConnectionState.Connected, "bağlandı");
            // NTP referansı var, reader saati henüz ölçülmedi → kırmızı ve eşitleme gerekli: düğme görünür.
            var clock = new ReferenceClock(new FixedTime(), ["test.ntp"]);
            Assert.True(await clock.RefreshAsync());
            rt.ReferenceClock = clock;
            var card = Assert.Single(rt.GetReaderDashboard(new ReaderRateTracker()).Cards);
            Assert.Equal(ReaderLightColor.Red, card.Light.Color);
            Assert.NotNull(card.NtpNow);
            Assert.True(card.CanSync, card.SyncBlocker);

            // Resmi start verilmiş, sonuçlar kesinleşmemiş (aktif yarış) → yarış güvenliği: düğme gizlenir.
            var race = rt.Engine.Races.Single();
            rt.SetGun(race.Id, rt.Now, "test");
            card = Assert.Single(rt.GetReaderDashboard(new ReaderRateTracker()).Cards);
            Assert.False(card.CanSync);
            Assert.Contains("Aktif yarış", card.SyncBlocker, StringComparison.Ordinal);
        }
        finally
        {
            await rt.DisconnectAllAsync();
            client?.Dispose();
            listener.Stop();
        }
    }

    private sealed class FixedTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1));
    }

    [Fact]
    public void Son_bir_dakika_sayaci_sayac_orneklerinden_hesaplanir()
    {
        var t = new ReaderRateTracker();
        var t0 = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
        Assert.Equal((0L, TimeSpan.Zero), t.Observe(1, 100, t0));
        Assert.Equal((30L, TimeSpan.FromSeconds(30)), t.Observe(1, 130, t0.AddSeconds(30)));
        Assert.Equal((50L, TimeSpan.FromSeconds(60)), t.Observe(1, 150, t0.AddSeconds(60)));
        // 90. sn: pencere 30..90 → 130'dan bu yana 40.
        Assert.Equal((40L, TimeSpan.FromSeconds(60)), t.Observe(1, 170, t0.AddSeconds(90)));
        // Okuma gelmezse dakika sonra 0.
        Assert.Equal(0L, t.Observe(1, 170, t0.AddSeconds(200)).Reads);
        // Sayaç azalırsa (yeniden sayım) geçmiş atılır, negatif değer üretilmez.
        Assert.Equal(0L, t.Observe(1, 5, t0.AddSeconds(201)).Reads);
        // Reader'lar birbirinden bağımsız.
        Assert.Equal(0L, t.Observe(2, 999, t0.AddSeconds(201)).Reads);
        t.Keep([2]);
        Assert.Equal((0L, TimeSpan.Zero), t.Observe(1, 50, t0.AddSeconds(202)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(40)]
    public void Kart_yerlesimi_pencereye_gore_otomatik_ve_20_reader_tam_ekrana_sigar(int count)
    {
        // 1920×1080 tam ekran gövde alanı (özet şeridi ve başlık hariç yaklaşık).
        var full = ReaderCardLayout.Decide(count, 1880, 900);
        Assert.True(full.Columns * full.Rows >= count);
        Assert.True(full.CardWidth >= ReaderCardLayout.MinWidth && full.CardHeight >= ReaderCardLayout.MinHeight);
        Assert.True(full.CardWidth <= ReaderCardLayout.MaxWidth);
        if (count <= 24) Assert.False(full.Scroll);   // 20+ reader aynı ekranda, kaydırmasız
        // Genişlik sığmalı: sütunlar pencereyi taşmaz.
        Assert.True(full.Columns * full.CardWidth + (full.Columns - 1) * ReaderCardLayout.Gap <= 1880 + 0.01);
        // Küçük pencerede okunur en küçük boyut korunur, gerekirse dikey kaydırma.
        var small = ReaderCardLayout.Decide(count, 700, 420);
        Assert.True(small.CardWidth >= ReaderCardLayout.MinWidth);
        Assert.True(small.Columns * small.CardWidth + (small.Columns - 1) * ReaderCardLayout.Gap <= 700 + 0.01 || small.Columns == 1);
        if (!small.Scroll) Assert.True(small.Rows * small.CardHeight + (small.Rows - 1) * ReaderCardLayout.Gap <= 420 + 0.01);
    }

    [Fact]
    public async Task Yirmi_reader_ile_dashboard_okumasi_hizlidir()
    {
        using var dir = new TempDir();
        await using var rt = NewRace(dir, 20);
        var rates = new ReaderRateTracker();
        rt.GetReaderDashboard(rates);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) rt.GetReaderDashboard(rates);
        // Saniyede bir okunur; 20 reader için tur başına ortalama 50 ms'den az (arayüz ve veri toplama etkilenmez).
        Assert.True(sw.Elapsed.TotalMilliseconds / 20 < 50, $"Ortalama {sw.Elapsed.TotalMilliseconds / 20:0.0} ms");
    }
}
