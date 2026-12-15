using System.Windows.Threading;
using Timing.App;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 61: merkezi envanterin TEK veri kaynağı ve değişiklik bildirimi. Kök neden (Revizyon 60): Ayarlar penceresindeki senkronizasyon
/// kutudaki (henüz kaydedilmemiş) sunucu adresini kullanıyor, kurulum sihirbazı ise kayıtlı ayarı okuyordu (adres boşken yalnızca yerel envanter);
/// ayrıca açık pencereler senkronizasyondan sonra kendini yenilemiyordu. Şimdi:
///  • Ayarlar'dan senkronizasyon / anahtar kaydı adresi önce ayarlara yazar (<see cref="CommitCentralServerUrl"/>) — herkes aynı adresi kullanır.
///  • Her durum değişiminde önbellek kimliği (adres + özet + revizyon) karşılaştırılır; değiştiyse arayüz iş parçacığında
///    <see cref="CentralInventoryUpdated"/> yayımlanır (elle, otomatik, yeni yarış öncesi, Ayarlar, Envanter penceresi — hangi yoldan olursa).
///  • Ayarlar, Envanter penceresi ve kurulum sihirbazı aynı servisi (<see cref="MainViewModel.CentralSync"/>) ve aynı önbelleği kullanır.
/// Açık / geçmiş yarışların reader kayıtları ve bağlantıları DEĞİŞMEZ (yarış kendi kaydını tutar).
/// </summary>
public sealed partial class MainViewModel
{
    private string _centralFingerprint = "";

    /// <summary>Merkezi envanter içeriği (ya da kullanılan sunucu) değişti — arayüz iş parçacığında.</summary>
    public event Action? CentralInventoryUpdated;

    /// <summary>Senkronizasyon durumu değişti — arayüz iş parçacığında.</summary>
    public event Action<CentralSyncState>? CentralStateChanged;

    /// <summary>Envanter içeriği her değiştiğinde artar (tanılama / pencerelerin eskimiş liste denetimi).</summary>
    public long CentralInventoryVersion { get; private set; }

    /// <summary>Kayıtlı (ayarlardaki) merkezi sunucu adresi, normalleştirilmiş; tanımsızsa boş.</summary>
    public string CentralServerUrl => Settings.CentralServerUrl.Trim().TrimEnd('/');

    private void WatchCentralSync(CentralInventorySync sync)
    {
        _centralFingerprint = Fingerprint(sync.State);
        sync.StateChanged += OnCentralSyncState;
    }

    private static string Fingerprint(CentralSyncState st) =>
        string.Join("|", st.ServerUrl.ToLowerInvariant(), st.HasCache ? "1" : "0", st.ContentSha256, st.Revision?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");

    private void OnCentralSyncState(CentralSyncState st)
    {
        string fp = Fingerprint(st);
        bool changed;
        lock (_centralFingerprintGate)
        {
            changed = fp != _centralFingerprint;
            _centralFingerprint = fp;
        }
        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                CentralStateChanged?.Invoke(st);
                if (!changed) return;
                CentralInventoryVersion++;
                if (Runtime is { } rt) RefreshControlPorts(rt);   // Revizyon 98: açık yarışın reader kontrol portları yenilenir (kayıt değişmez)
                _log.Info($"Merkezi envanter güncellendi (revizyon {st.Revision?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—"}, {st.Computers} bilgisayar, {st.Readers} reader); açık cihaz seçim listeleri yenileniyor. Yarışların atanmış cihazları değişmez.");
                CentralInventoryUpdated?.Invoke();
            }
            catch (Exception ex)
            {
                _log.Error("Merkezi envanter değişikliği arayüze yansıtılamadı", ex);
            }
        }, DispatcherPriority.Background);
    }

    private readonly Lock _centralFingerprintGate = new();

    /// <summary>
    /// Ayarlar penceresinde senkronizasyon / anahtar kaydı yapılırken kutudaki adres ayarlara hemen yazılır (Revizyon 61 kök neden düzeltmesi):
    /// böylece Envanter penceresi ve kurulum sihirbazı da AYNI sunucunun önbelleğini kullanır.
    /// </summary>
    public void CommitCentralServerUrl(string url)
    {
        _ = CentralSync;   // servis yoksa kurulur (durum ve bildirim aynı nesneden)
        string normalized = (url ?? "").Trim().TrimEnd('/');
        if (string.Equals(CentralServerUrl, normalized, StringComparison.OrdinalIgnoreCase)) return;
        var old = Settings;
        var updated = Settings.Clone();
        updated.CentralServerUrl = normalized;
        updated.Normalize();
        Settings = updated;
        SaveSettings();
        LogCriticalChanges(old, updated);
        OnCentralSettingsChanged(old, updated);
    }
}
