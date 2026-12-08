using Timing.App;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 60: YBT.exe senkronizasyon kodunun GERÇEK Docker test sunucusuna (ybt-test, 127.0.0.1:8089) karşı denenmesi. Yalnızca
/// <c>tools\docker-testleri.ps1</c> ortam değişkenlerini verdiğinde çalışır (<c>YBT_R60_PHASE</c>, <c>YBT_R60_URL</c>, <c>YBT_R60_KEY_FILE</c>,
/// <c>YBT_R60_DIR</c>, <c>YBT_R60_TAG</c>); aksi halde hiçbir şey denetlemeden geçer (sunucu depoda değil). Aşamalar: online (ilk alım + 304),
/// changed (Web Admin'de ad / IP değişti, reader devre dışı → kimlik aynı), offline (Nginx durduruldu → ulaşılamıyor, önbellek aynı),
/// revoked (anahtar iptal → 401, önbellek aynı). Anahtar yalnızca geçici dosyadan okunur, yazdırılmaz.
/// </summary>
public sealed class Revizyon60DockerTests
{
    private static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";

    [Fact]
    public async Task Gercek_docker_sunucusuyla_envanter_senkronizasyonu()
    {
        string phase = Env("YBT_R60_PHASE");
        if (phase.Length == 0) return;
        string url = Env("YBT_R60_URL"), dir = Env("YBT_R60_DIR"), tag = Env("YBT_R60_TAG");
        Assert.False(string.IsNullOrEmpty(url) || string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(tag), "YBT_R60_URL / DIR / TAG eksik");
        var sync = new CentralInventorySync(dir, new AppLog(Path.Combine(dir, "kayitlar")));
        string cacheFile = sync.CacheFile(url), copy = Path.Combine(dir, "onbellek-kopya.json"), uidFile = Path.Combine(dir, "com1-uid.txt");
        switch (phase)
        {
            case "online":
            {
                sync.Secrets.Save(url, File.ReadAllText(Env("YBT_R60_KEY_FILE")).Trim());
                var first = await sync.SyncAsync(url, "docker testi");
                Assert.True(first.Status == CentralSyncStatus.Ok, first.Message);
                var cache = sync.LoadCache(url, out _)!;
                var com1 = cache.Computers.Single(c => c.Name == "SPOR-COM1" + tag);
                var com2 = cache.Computers.Single(c => c.Name == "SPOR-COM2" + tag);
                var r1 = cache.Readers.Single(r => r.Name == "COM1-RD1" + tag);
                var r3 = cache.Readers.Single(r => r.Name == "COM2-RD1" + tag);
                Assert.Equal(2, cache.Readers.Count(r => r.ComputerUid == com1.Uid));
                Assert.Equal(r1.Ip, r3.Ip);
                Assert.Equal(com2.Uid, r3.ComputerUid);
                var second = await sync.SyncAsync(url, "docker testi");
                Assert.True(second.Status == CentralSyncStatus.Ok && !second.Changed && second.Message.Contains("304"), second.Message);
                File.WriteAllText(uidFile, com1.Uid);
                // Birleşik görünüm: merkezi bilgisayarda iki reader, devre dışı olmayanlar seçilebilir.
                var merged = DeviceInventory.CreateDefault().WithCentral(cache);
                Assert.Equal(2, merged.ReadersFor(DeviceInventory.CentralPrefix + com1.Uid).Count);
                break;
            }
            case "changed":
            {
                var r = await sync.SyncAsync(url, "docker testi");
                Assert.True(r.Status == CentralSyncStatus.Ok && r.Changed, r.Message);
                var cache = sync.LoadCache(url, out _)!;
                string uid = File.ReadAllText(uidFile).Trim();
                var com1 = cache.Computers.Single(c => c.Uid == uid);
                Assert.Equal("SPOR-COM1" + tag + "-YENI", com1.Name);
                Assert.Equal("10.77.0.10", com1.Address);
                Assert.False(cache.Readers.Single(x => x.Name == "COM1-RD2" + tag).Enabled);
                var merged = DeviceInventory.CreateDefault().WithCentral(cache);
                Assert.False(merged.IsEnabled(DeviceInventory.CentralPrefix + cache.Readers.Single(x => x.Name == "COM1-RD2" + tag).Uid));
                File.Copy(cacheFile, copy, overwrite: true);
                break;
            }
            case "offline":
            case "revoked":
            {
                var r = await sync.SyncAsync(url, "docker testi", TimeSpan.FromSeconds(5));
                Assert.True(r.Status == (phase == "offline" ? CentralSyncStatus.Unreachable : CentralSyncStatus.Unauthorized), r.Status + ": " + r.Message);
                Assert.Equal(File.ReadAllText(copy), File.ReadAllText(cacheFile));
                Assert.True(sync.State.HasCache);
                string logs = string.Concat(Directory.GetFiles(Path.Combine(dir, "kayitlar")).Select(File.ReadAllText));
                Assert.DoesNotContain(File.ReadAllText(Env("YBT_R60_KEY_FILE")).Trim(), logs);
                break;
            }
            default:
                Assert.Fail("Bilinmeyen YBT_R60_PHASE: " + phase);
                break;
        }
    }
}
