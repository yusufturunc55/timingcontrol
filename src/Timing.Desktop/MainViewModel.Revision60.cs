using Timing.App;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 60: merkezi envanter senkronizasyonunun ana pencereye bağlanması. Tetikleyiciler: program açılışı, elle (Ayarlar → Merkezi Sunucu),
/// yeni yarış oluşturmadan önce (kısa süre beklenir, sonuç ne olursa olsun yarış oluşturulur) ve ayarlanan aralıkta otomatik. Senkronizasyon
/// iş parçacığı havuzunda çalışır (arayüz donmaz), aynı anda tek istek açılır. Yarış zamanlaması, reader bağlantıları, ham okumalar ve
/// sonuçlar sunucudan BAĞIMSIZDIR — sunucu kapalıyken de her şey yerel olarak çalışır.
/// </summary>
public sealed partial class MainViewModel
{
    private CentralInventorySync? _centralSync;
    private DateTime _nextCentralSyncUtc = DateTime.MinValue;

    public CentralInventorySync CentralSync => _centralSync ??= CreateCentralSync();

    private CentralInventorySync CreateCentralSync()
    {
        var sync = new CentralInventorySync(Paths.Root, _log);
        sync.Refresh(Settings.CentralServerUrl);
        WatchCentralSync(sync);   // Revizyon 61: içerik değişince açık pencereler bilgilendirilir
        return sync;
    }

    /// <summary>Merkezi senkronizasyon yapılandırılmış mı (adres + kayıtlı kimlik: Revizyon 87 eşleştirmesi ya da eski anahtar).</summary>
    public bool CentralConfigured => Settings.CentralServerUrl.Trim().Length > 0 && CentralSync.State.HasKey;

    /// <summary>Yerel envanter dosyası (merkezi kayıtlar olmadan) — yerel envanteri değiştiren işlemler bunu kullanır.</summary>
    public DeviceInventory LoadLocalInventory()
    {
        var inventory = DeviceInventory.Load(Paths.InventoryPath, out string? note);
        if (note is not null) { if (inventory.LoadFailed) _log.Warn(note); else _log.Info(note); }
        return inventory;
    }

    /// <summary>
    /// Kurulum seçimlerinde kullanılan envanter: yerel envanter + (sunucu adresi tanımlıysa) bu sunucunun son SAĞLAM merkezi önbelleği. Merkezi
    /// kayıtlar salt okunur, kaynakları ayrı ("merkezi"), yerel kayıtlarla ad / IP benzerliğinden birleştirilmez. Ağ isteği yapılmaz.
    /// </summary>
    /// <summary>
    /// Revizyon 98: açık yarışın reader kontrol (saat) portlarını merkezi envanterden yeniler — yarış kaydı / reader kaydı DEĞİŞMEZ, eşleştirme
    /// gerekmez. Hata olursa önceki değerler kalır (yoksa IPICO varsayılanı 9999).
    /// </summary>
    public void RefreshControlPorts(EventRuntime runtime)
    {
        try
        {
            var ports = EventRuntime.ControlPortsOf(LoadInventory());
            runtime.InventoryControlPorts = ports;
            _log.Info($"Reader kontrol portları merkezi envanterden alındı ({ports.Count} reader).");
        }
        catch (Exception ex)
        {
            _log.Warn("Reader kontrol portları envanterden alınamadı (önceki değerler / IPICO varsayılanı 9999 kullanılır): " + ex.Message);
        }
    }

    public DeviceInventory LoadInventory()
    {
        var local = LoadLocalInventory();
        string url = Settings.CentralServerUrl.Trim();
        if (url.Length == 0) return local;
        var cache = CentralSync.LoadCache(url, out string? problem);
        if (problem is not null) _log.Warn("Merkezi envanter önbelleği kullanılamadı (yalnızca yerel envanter): " + problem);
        return local.WithCentral(cache);
    }

    /// <summary>Senkronizasyonu başlatır (arka planda; arayüz beklemez). Adres ya da anahtar yoksa ağ isteği yapılmaz.</summary>
    public Task<CentralSyncResult> SyncCentralAsync(string reason, TimeSpan? timeout = null)
    {
        _nextCentralSyncUtc = DateTime.UtcNow.AddSeconds(Math.Max(15, Settings.CentralSyncIntervalSeconds));
        return CentralSync.SyncAsync(Settings.CentralServerUrl, reason, timeout);
    }

    /// <summary>Açılışta bir kez (yapılandırılmışsa). Hata fırlatmaz.</summary>
    private void StartCentralSyncAtStartup()
    {
        try
        {
            if (!CentralConfigured) return;
            _ = SyncCentralAsync("açılış");
        }
        catch (Exception ex)
        {
            _log.Error("Merkezi envanter senkronizasyonu başlatılamadı (yerel çalışma etkilenmez)", ex);
        }
    }

    /// <summary>Zamanlayıcıdan (250 ms) — otomatik senkronizasyon zamanı geldiyse başlatır. Süren iş varsa yenisi açılmaz.</summary>
    private void CentralSyncTick()
    {
        if (_centralSync is null || !Settings.CentralAutoSync || DateTime.UtcNow < _nextCentralSyncUtc) return;
        if (!CentralConfigured || CentralSync.IsRunning)
        {
            _nextCentralSyncUtc = DateTime.UtcNow.AddSeconds(Math.Max(15, Settings.CentralSyncIntervalSeconds));
            return;
        }
        _ = SyncCentralAsync("otomatik");
    }

    /// <summary>Yeni yarış oluşturmadan önce en çok birkaç saniye senkronizasyon beklenir; sonuç ne olursa olsun yarış oluşturulur.</summary>
    private async Task SyncBeforeNewRaceAsync()
    {
        try
        {
            if (!CentralConfigured) return;
            var task = SyncCentralAsync("yeni yarış öncesi", TimeSpan.FromSeconds(5));
            await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(6))).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Error("Yeni yarış öncesi merkezi envanter senkronizasyonu yapılamadı (yerel envanterle devam)", ex);
        }
    }

    /// <summary>Ayarlar değişince: adres değiştiyse durum o sunucunun önbelleğinden kurulur ve (yapılandırılmışsa) hemen senkronize edilir.</summary>
    private void OnCentralSettingsChanged(AppSettings old, AppSettings now)
    {
        if (_centralSync is null) return;
        bool urlChanged = !CentralInventoryCache.SameServer(old.CentralServerUrl, now.CentralServerUrl);
        if (urlChanged) _centralSync.Refresh(now.CentralServerUrl);
        if (urlChanged || old.CentralAutoSync != now.CentralAutoSync || old.CentralSyncIntervalSeconds != now.CentralSyncIntervalSeconds)
        {
            _nextCentralSyncUtc = urlChanged ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(now.CentralSyncIntervalSeconds);
        }
    }
}
