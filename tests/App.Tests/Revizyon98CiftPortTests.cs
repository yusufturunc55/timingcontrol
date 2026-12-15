using System.Runtime.CompilerServices;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 98: reader ÇİFT PORT standardı (YBT.exe) — merkezi envanterden gelen kontrol portu ayrı okunur, mevcut yarışın reader kaydı
/// DEĞİŞTİRİLMEDEN saat ölçümü reader'ın kendi kontrol portuna gider; veri portu = kontrol portu ise chip bağlantısı açılmaz.
/// Ağ testleri yalnızca 127.0.0.1'deki sahte IPICO kontrol sunucusuna (gerçek cihaz testi DEĞİLDİR).
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public sealed class Revizyon98CiftPortTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string Rd1 = "AAAAAAAA-0000-0000-0000-000000000098", Rd2 = "aaaaaaaa-0000-0000-0000-000000000099";

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private static string Snapshot(int? control1, int? control2) => JsonSerializer.Serialize(new
    {
        schema = 1, revision = 3, generatedUtc = "2026-12-15T10:00:00Z", contentSha256 = "sha-98",
        computers = Array.Empty<object>(),
        readers = new object[]
        {
            new { deviceUid = Rd1, name = "RD-98", ip = "127.0.0.1", tcpPort = 10000, dataPort = 10000, controlPort = control1, computerUid = (string?)null, connectionMethod = "direct_ethernet", enabled = true, description = "" },
            new { deviceUid = Rd2, name = "RD-99", ip = "127.0.0.1", tcpPort = 10100, computerUid = (string?)null, connectionMethod = "direct_ethernet", enabled = true, description = "" },   // eski sunucu: alan yok
        },
    });

    [Fact]
    public void Envanter_kontrol_portunu_ayri_okur_eski_sunucu_alani_gondermezse_varsayilan()
    {
        var cache = CentralInventorySync.Parse(Snapshot(9998, null), Url, null);
        Assert.Equal(9998, cache.Readers.Single(r => r.Name == "RD-98").ControlPort);
        Assert.Equal(10000, cache.Readers.Single(r => r.Name == "RD-98").TcpPort);
        Assert.Null(cache.Readers.Single(r => r.Name == "RD-99").ControlPort);
        var inv = DeviceInventory.CreateDefault().WithCentral(cache);
        var ports = EventRuntime.ControlPortsOf(inv);
        Assert.Equal(9998, ports[DeviceInventory.CentralPrefix + Rd1.ToLowerInvariant()]);
        Assert.False(ports.ContainsKey(DeviceInventory.CentralPrefix + Rd2));   // tanımsız → genel varsayılan
        Assert.Equal(10000, inv.Reader(DeviceInventory.CentralPrefix + Rd1.ToLowerInvariant())!.Port);   // veri portu ayrı alan

        // Geçersiz kontrol portu doğrulamadan geçmez → yanıt önbelleğe yazılmaz (son sağlam önbellek korunur).
        Assert.Empty(CentralInventoryCache.Validate(cache));
        Assert.Contains(CentralInventoryCache.Validate(CentralInventorySync.Parse(Snapshot(70000, null), Url, null)), p => p.Contains("geçersiz kontrol portu", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Mevcut_yaris_reader_kaydi_degismeden_saat_reader_kendi_kontrol_portundan_olculur()
    {
        await using var general = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromSeconds(30));
        await using var own = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(2345));
        using var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R98 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        try
        {
            rt.SaveRaceInfo("R98 Test", new DateTime(2027, 5, 9), "Test");
            rt.ReferenceZone = TimeZoneInfo.Local;
            rt.IpicoControlPort = general.Port;   // genel (eski) değer
            rt.LocalAddresses = () => [];
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
            rt.SetSharedStartFinish(race.Id, true);
            var added = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
            // Önceki sürümde merkezi envanterden atanmış reader kaydı (yalnızca veri portu saklı).
            var reader = rt.SaveReader(added.Config with { DeviceId = DeviceInventory.CentralPrefix + Rd1 });
            var stored = reader.Config;

            // Envanter bilgisi yokken genel port.
            Assert.Equal(general.Port, rt.ControlPortFor(stored));
            Assert.Null(rt.InventoryControlPortOf(stored));

            // Merkezi envanter yenilendi: reader'ın kontrol portu ayrı alandan gelir.
            rt.InventoryControlPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [DeviceInventory.CentralPrefix + Rd1.ToLowerInvariant()] = own.Port };
            Assert.Equal(own.Port, rt.ControlPortFor(stored));
            var report = await rt.MeasureReaderClockAsync(stored.Id);
            Assert.True(report.Ok, report.Message);
            Assert.EndsWith(":" + own.Port, report.Endpoint, StringComparison.Ordinal);
            var m = report.Measurement!;
            Assert.InRange((m.ReaderMinusPcUtc - LocalOffset - TimeSpan.FromMilliseconds(2345)).Duration().TotalMilliseconds, 0, m.HalfWidth.TotalMilliseconds + 15);
            Assert.Empty(general.Commands);                       // genel porta komut gitmedi
            Assert.All(own.Commands, c => Assert.True(c is "help" or "getdate" or IpicoControlProtocol.IpxGetDateFrame, c));   // Revizyon 100: IP-X Get-Date de salt okunur; saat değişmedi

            // Yarış kaydı DEĞİŞMEDİ (yeniden oluşturma / yeniden eşleştirme yok; veri portu aynı).
            Assert.Equal(stored, rt.Readers.Single(r => r.Config.Id == stored.Id).Config);
            Assert.Equal(10000, rt.Readers.Single(r => r.Config.Id == stored.Id).Config.Port);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }

    [Fact]
    public async Task Veri_portu_kontrol_portuyla_ayniysa_chip_baglantisi_acilmaz()
    {
        using var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R98 Port", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        try
        {
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
            rt.SetSharedStartFinish(race.Id, true);
            var added = rt.AddDirectReader("127.0.0.1", 9100, rt.MainFinish!.Id, connect: false).Reader;
            var cfg = rt.SaveReader(added.Config with { DeviceId = DeviceInventory.CentralPrefix + Rd1 }).Config;
            Assert.Null(rt.DataPortConflict(cfg));
            rt.InventoryControlPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [DeviceInventory.CentralPrefix + Rd1.ToLowerInvariant()] = 9100 };
            Assert.Contains("veri portu ile kontrol portu aynı (9100)", rt.DataPortConflict(cfg), StringComparison.Ordinal);
            Assert.Contains("kontrol (saat) portudur", rt.DataPortConflict(cfg with { Port = IpicoControlProtocol.DefaultPort }), StringComparison.Ordinal);   // Revizyon 94 kuralı korunur
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Timing.App", "EventRuntime.cs"));
            Assert.Contains("DataPortConflict(runtime.Config) is { } portWhy", src, StringComparison.Ordinal);
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }
}
