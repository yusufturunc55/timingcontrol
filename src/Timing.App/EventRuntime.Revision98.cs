using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 98: reader ÇİFT PORT standardı. Yarışın reader kaydındaki <see cref="ReaderConfig.Port"/> ham chip VERİ portudur (chip okumaları);
/// saat okuma, NTP eşitleme ve cihaz komutları reader'ın KONTROL portuna gider. Merkezi envanterdeki (Web Admin) reader'ın kontrol portu
/// envanterden CANLI okunur — yarış kaydı değişmez, yarışın yeniden oluşturulması / cihazların yeniden eşleştirilmesi gerekmez. Envanterde
/// değer yoksa (yerel / elle eklenen reader, alanı göndermeyen eski sunucu) IPICO belgelenmiş varsayılanı (<see cref="IpicoControlPort"/>) kullanılır.
/// </summary>
public sealed partial class EventRuntime
{
    private IReadOnlyDictionary<string, int> _inventoryControlPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Revizyon 98: envanter anahtarı → kontrol portu (masaüstü merkezi envanter güncellenince yeniler). Yalnızca 1–65535 değerler.</summary>
    public IReadOnlyDictionary<string, int> InventoryControlPorts
    {
        get => _inventoryControlPorts;
        set => _inventoryControlPorts = value ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Revizyon 98: envanterdeki reader'ların kontrol portları (geçersiz / tanımsız değer atlanır; aynı anahtar bir kez).</summary>
    public static IReadOnlyDictionary<string, int> ControlPortsOf(DeviceInventory? inventory)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (inventory is null) return map;
        foreach (var r in inventory.Readers)
        {
            if (r.ControlPort is >= 1 and <= 65535 && r.Key.Trim().Length > 0) map.TryAdd(r.Key.Trim(), r.ControlPort);
        }
        return map;
    }

    /// <summary>Revizyon 98: reader'ın envanterdeki kontrol portu (yoksa null — genel varsayılan kullanılır).</summary>
    public int? InventoryControlPortOf(ReaderConfig c)
    {
        if (InventoryKeyOf(c) is not { } key) return null;
        if (_inventoryControlPorts.TryGetValue(key, out int p) && p is >= 1 and <= 65535) return p;
        var inv = Inventory?.Readers.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
        return inv?.ControlPort is int q and >= 1 and <= 65535 ? q : null;
    }

    /// <summary>Revizyon 98: saat / cihaz komutlarının gideceği kontrol portu (envanter, yoksa genel değer — testte sahte sunucunun portu).</summary>
    public int ControlPortFor(ReaderConfig c) => InventoryControlPortOf(c) ?? IpicoControlPort;

    /// <summary>
    /// Revizyon 98: veri portu bu reader'ın kontrol portuyla aynıysa (ya da IPICO kontrol portu 9999 ise) chip veri bağlantısı AÇILMAZ — kontrol
    /// portu saat yanıtı verir ama chip okuması gelmez (Revizyon 92 / 94 kök neden). Boş = sorun yok.
    /// </summary>
    public string? DataPortConflict(ReaderConfig c)
    {
        int control = ControlPortFor(c);
        if (c.Port == IpicoControlProtocol.DefaultPort)
        {
            return $"Port yapılandırma hatası: {c.Host}:{c.Port} IPICO kontrol (saat) portudur, chip okuması bu porttan gelmez; reader'ın veri portunu (IPICO varsayılanı {AppSettings.DefaultPort}) girin.";
        }
        return c.Port == control
            ? $"Port yapılandırma hatası: {c.Name} için veri portu ile kontrol portu aynı ({c.Port}); chip okuması veri portundan gelir (IPICO varsayılanı {AppSettings.DefaultPort})."
            : null;
    }
}
