using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 45: envanterdeki bir reader'ın bu yarıştaki kullanımı (hangi bilgisayar, hangi ölçüm noktası, hangi mesafeler).</summary>
public sealed record InventoryReaderUse(string Key, int ReaderId, string ComputerName, int PointId, string PointName, IReadOnlyList<string> Races)
{
    public string Text => $"{ComputerName} · {PointName}" + (Races.Count > 0 ? $" ({string.Join(", ", Races)})" : "");
}

/// <summary>Revizyon 45: kutucuklu seçimin sonucu.</summary>
public sealed record InventoryAssignResult(string ComputerName, IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Kept);

public sealed partial class EventRuntime
{
    /// <summary>Envanterden atanan reader kaydının DeviceId öneki (ör. "envanter:RD03").</summary>
    public const string InventoryReaderPrefix = "envanter:";

    /// <summary>Kurulum seçiminde "Ana Makine" kutucuğunun adı (ana makine kaydı yoksa bu adla oluşturulur).</summary>
    public const string MainMachineName = "Ana Makine";

    /// <summary>
    /// Reader kaydı envanterden atanmışsa envanter kimliği (yoksa null). Yerel envanter: "envanter:RD03" → "RD03". Revizyon 60: merkezi envanter
    /// (Web Admin) reader'ı DeviceId'de "merkezi:&lt;GUID&gt;" olarak tutulur; kimlik metnin tamamıdır (IP / ad değişse de aynı kalır).
    /// </summary>
    public static string? InventoryKeyOf(ReaderConfig c) =>
        c.DeviceId is not { } d ? null
        : d.StartsWith(InventoryReaderPrefix, StringComparison.Ordinal) && d.Length > InventoryReaderPrefix.Length ? d[InventoryReaderPrefix.Length..]
        : DeviceInventory.IsCentralKey(d) && d.Length > DeviceInventory.CentralPrefix.Length ? d.ToLowerInvariant()
        : null;

    /// <summary>Revizyon 60: envanter kimliğinden yarış reader kaydının DeviceId'si (yerel "envanter:RDnn", merkezi "merkezi:&lt;GUID&gt;").</summary>
    public static string InventoryDeviceId(string inventoryKey) =>
        DeviceInventory.IsCentralKey(inventoryKey) ? inventoryKey.Trim().ToLowerInvariant() : InventoryReaderPrefix + inventoryKey.Trim();

    /// <summary>Revizyon 60: yarış meta'sı — merkezi envanterden seçilen bilgisayarların kimliği (yarıştaki ad → Web Admin GUID). Şema değişmez.</summary>
    public const string CentralComputerUidsKey = "central_computer_uids";

    /// <summary>
    /// Revizyon 60: yarıştaki bilgisayar adı merkezi envanterden seçildiyse kimliği ("merkezi:&lt;GUID&gt;"; yoksa null). Web Admin'de ad değişse
    /// de yarış kaydı ve bu bağ değişmez (yarış seçildiği andaki adı tutar).
    /// </summary>
    public string? CentralComputerKeyOf(string computerName)
    {
        var map = ReadCentralComputerUids();
        return map.TryGetValue(computerName.Trim(), out string? uid) ? DeviceInventory.CentralPrefix + uid : null;
    }

    private Dictionary<string, string> ReadCentralComputerUids()
    {
        try
        {
            return Db.GetSetting(CentralComputerUidsKey) is { Length: > 0 } json
                ? new Dictionary<string, string>(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [], StringComparer.OrdinalIgnoreCase)
                : new(StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Text.Json.JsonException ex)
        {
            _log.Warn("Yarış meta'sındaki merkezi bilgisayar kimlikleri okunamadı (yok sayıldı): " + ex.Message);
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void RememberCentralComputer(string computerName, string inventoryKey)
    {
        if (!DeviceInventory.IsCentralKey(inventoryKey)) return;
        var map = ReadCentralComputerUids();
        string uid = inventoryKey.Trim()[DeviceInventory.CentralPrefix.Length..].ToLowerInvariant();
        if (map.TryGetValue(computerName.Trim(), out string? had) && had == uid) return;
        map[computerName.Trim()] = uid;
        Db.SetSetting(CentralComputerUidsKey, System.Text.Json.JsonSerializer.Serialize(map));
    }

    /// <summary>IP adresi henüz tanımlanmamış (envanterde boş) reader kaydı: kayıt geçerlidir, bağlantı kurulmaz.</summary>
    public static bool HasNoAddress(ReaderConfig c) => c.Host.Trim().Length == 0;

    /// <summary>Bu yarışta envanter reader'larının kullanımı (envanter kimliği → kullanım). Yalnızca okur.</summary>
    public IReadOnlyDictionary<string, InventoryReaderUse> InventoryReaderUses()
    {
        var result = new Dictionary<string, InventoryReaderUse>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Readers)
        {
            if (InventoryKeyOf(r.Config) is not { } key || result.ContainsKey(key)) continue;
            var point = Engine.Points.FirstOrDefault(p => p.Id == r.Config.PointId);
            string pc = ComputerKey(r.Config).Length == 0 ? MainComputerName() : r.Config.ComputerName;
            result[key] = new InventoryReaderUse(key, r.Config.Id, pc, r.Config.PointId, point?.Name ?? "?", point is null ? [] : RacesUsingPoint(point.Id));
        }
        return result;
    }

    /// <summary>Bilgisayarın bu yarışta atandığı noktaların adları (kutucukta bilgi olarak).</summary>
    public IReadOnlyList<string> ComputerPointNames(string computerName)
    {
        var tree = GetDeviceTree();
        return [.. tree.Races.SelectMany(r => r.Points).Where(p => p.Computers.Any(c => SameName(c.Computer.Name, computerName)))
            .Select(p => p.Point.Name).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private string MainComputerName() => Db.GetComputers().FirstOrDefault(c => c.Role == 0)?.Name ?? MainMachineName;

    /// <summary>
    /// Revizyon 45: kurulumda kutucuklarla seçilen bilgisayarı ve reader'ları, seçimin açıldığı ölçüm noktasına atar (mesafe / nokta yeniden sorulmaz).
    /// <paramref name="computer"/> null = ana makine. Bilgisayar yarışta yoksa envanterdeki ad ve adresle oluşturulur; varsa (aynı ad) kullanılır.
    /// <paramref name="readers"/>: bu bilgisayarın BU noktadaki reader'larının yeni hali — işaretli olmayan (önceden atanmış) envanter reader'ları
    /// bu noktadan kaldırılır (ham okuması olan reader kaldırılmaz → hata, hiçbir şey değişmez).
    /// Kurallar: bir envanter reader'ı yarışta tek kayıttır — başka bilgisayarda ya da başka noktada kullanılıyorsa reddedilir (ortak nokta kullanan
    /// mesafelerde aynı kayıt kendiliğinden ortaktır). Doğrudan ağ reader'ları henüz atanamaz. Adres yoksa boş kalır (sahte IP üretilmez).
    /// Önce bütün denetimler yapılır; geçmezse hiçbir kayıt değişmez.
    /// </summary>
    public InventoryAssignResult AssignInventoryDevices(int pointId, InventoryComputer? computer, IReadOnlyList<InventoryReader> readers)
    {
        EnsureWritable();
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId) ?? throw new ArgumentException("Ölçüm noktası bulunamadı.");
        if (readers.GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"\"{twice.First().Name}\" iki kez seçildi.");
        }
        if (readers.FirstOrDefault(r => r.Link != DeviceLink.ViaComputer) is { } direct)
        {
            throw new ArgumentException($"\"{direct.Name}\" doğrudan ağ bağlantılı reader olarak tanımlı; bu bağlantı yöntemi merkezi sunucu gerektirir ve henüz desteklenmiyor.");
        }
        // Revizyon 46: reader envanterde başka bir bilgisayara bağlıysa bu bilgisayara atanamaz (bağ boşsa serbest).
        string ownerKey = computer?.Key ?? DeviceInventory.MainOwnerKey;
        if (readers.FirstOrDefault(r => DeviceInventory.BelongsElsewhere(r, ownerKey)) is { } foreign)
        {
            string owner = Inventory?.ComputerDisplay(foreign.Computer) ?? foreign.Computer;
            throw new ArgumentException($"\"{foreign.Name}\" envanterde \"{owner}\" bilgisayarına bağlı; \"{computer?.Name ?? MainMachineName}\" için seçilemez.");
        }

        // Revizyon 60: Web Admin'de devre dışı bırakılmış merkezi cihaz YENİ seçimde kullanılamaz (yarışta zaten kullanılan kayıt korunur).
        var usesBefore = InventoryReaderUses();
        if (Inventory is { } inventory)
        {
            if (readers.FirstOrDefault(r => !inventory.IsEnabled(r.Key) && !usesBefore.ContainsKey(r.Key)) is { } off)
            {
                throw new ArgumentException($"\"{off.Name}\" merkezi envanterde (Web Admin) devre dışı; yeni seçimde kullanılamaz.");
            }
            if (computer is not null && !inventory.IsEnabled(computer.Key) && Db.GetComputers().All(c => !SameName(c.Name, computer.Name)))
            {
                throw new ArgumentException($"\"{computer.Name}\" bilgisayarı merkezi envanterde (Web Admin) devre dışı; yeni seçimde kullanılamaz.");
            }
        }

        // ---- bilgisayar
        var stored = Db.GetComputers();
        ComputerRecord? record;
        string pcName;
        (string Ip, string ConnectionId) address = ("", "");
        if (computer is null)
        {
            record = stored.FirstOrDefault(c => c.Role == 0);
            pcName = record?.Name ?? MainMachineName;
        }
        else
        {
            pcName = computer.Name.Trim();
            if (pcName.Length == 0) throw new ArgumentException("Envanterdeki bilgisayarın adı boş.");
            record = stored.FirstOrDefault(c => SameName(c.Name, pcName));
            if (record is null)
            {
                try { address = SplitComputerAddress(computer.Address); }
                catch (ArgumentException ex) { throw new ArgumentException($"Envanterde \"{pcName}\" adresi geçersiz: {ex.Message}"); }
            }
        }
        bool mainFinishMain = (computer is null || record?.Role == 0) && pointId == MainFinish?.Id;
        string readerPcName = mainFinishMain ? "" : pcName;

        // ---- reader denetimleri (değişiklikten önce)
        var uses = usesBefore;
        var mine = Readers.Where(r => r.Config.PointId == pointId && InventoryKeyOf(r.Config) is not null && SameComputer(r.Config, pcName, computer is null || record?.Role == 0))
            .ToList();
        foreach (var inv in readers)
        {
            if (!uses.TryGetValue(inv.Key, out var use)) continue;
            if (mine.Any(r => r.Config.Id == use.ReaderId)) continue;
            throw new ArgumentException($"\"{inv.Name}\" zaten {use.Text} kullanılıyor. Aynı reader iki yerde kullanılamaz; önce oradan kaldırın.");
        }
        var remove = mine.Where(r => readers.All(x => !string.Equals(x.Key, InventoryKeyOf(r.Config), StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var r in remove)
        {
            if (r.Session is not null) throw new InvalidOperationException($"\"{r.Config.Name}\" bağlı; kaldırmadan önce bağlantıyı kesin.");
            if (Db.CountTagReadsForReader(r.Config.Id) > 0)
            {
                throw new InvalidOperationException($"\"{r.Config.Name}\" ham okuma içeriyor; kaydı korunur, bu noktadan kaldırılamaz (ham okumalar silinmez).");
            }
        }

        // ---- uygula
        ComputerInfo info;
        if (record is null)
        {
            info = SaveComputer(new ComputerRecord(0, pcName, address.ConnectionId, address.Ip, computer is null ? 0 : 1, pointId));
        }
        else
        {
            info = GetComputers().First(c => c.Stored && c.Id == record.Id);
            if (!GetDeviceTree().Races.SelectMany(r => r.Points).Any(p => p.Point.Id == pointId && p.Computers.Any(c => c.Computer.Id == info.Id && c.Linked)))
            {
                AssignComputerToPoint(info.Id, pointId);
            }
        }
        if (computer is not null) RememberCentralComputer(info.Name, computer.Key);
        var removed = new List<string>();
        foreach (var r in remove)
        {
            if (!DeleteReader(r.Config.Id)) throw new InvalidOperationException($"\"{r.Config.Name}\" kaldırılamadı (ham okuma içeriyor olabilir).");
            removed.Add(r.Config.Name);
        }
        var added = new List<string>();
        var kept = new List<string>();
        foreach (var inv in readers)
        {
            var existing = mine.FirstOrDefault(r => string.Equals(InventoryKeyOf(r.Config), inv.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                // Envanterde adres sonradan tanımlandıysa ve kayıtta boşsa doldurulur (bağlı değilken); var olan adres değiştirilmez.
                if (HasNoAddress(existing.Config) && inv.Ip.Trim().Length > 0 && existing.Session is null)
                {
                    SaveReader(existing.Config with { Host = inv.Ip.Trim(), Port = inv.Port });
                }
                kept.Add(existing.Config.Name);
                continue;
            }
            var config = new ReaderConfig(0, inv.Name, inv.Ip.Trim(), inv.Ip.Trim().Length > 0 ? inv.Port : 0, pointId, true,
                DeviceId: InventoryDeviceId(inv.Key), ComputerName: readerPcName, ComputerIp: mainFinishMain ? "" : info.Ip);
            SaveReader(config);
            added.Add(inv.Name);
        }
        _log.Info($"Revizyon 45 cihaz seçimi: \"{point.Name}\" — bilgisayar \"{info.Name}\"; eklenen reader: {Join(added)}; kaldırılan: {Join(removed)}; korunan: {Join(kept)}. " +
                  "Mesafe / nokta seçimi sorulmadı (seçimin açıldığı nokta).");
        StructureChanged?.Invoke();
        return new InventoryAssignResult(info.Name, added, removed, kept);

        static string Join(List<string> list) => list.Count == 0 ? "—" : string.Join(", ", list);
    }

    /// <summary>
    /// Revizyon 46: masaüstünün yüklediği cihaz envanteri (yalnızca denetim için: reader'ın envanterdeki bilgisayar bağı). Yoksa bu denetim yapılmaz.
    /// Yarış dosyasına yazılmaz.
    /// </summary>
    public DeviceInventory? Inventory { get; set; }

    /// <summary>
    /// Revizyon 46: noktadaki bilgisayar seçimini kaldırır — bu bilgisayarın bu noktadaki ENVANTER reader'ları kaldırılır, bilgisayar noktadan çıkar
    /// (bilgisayar kaydı silinmez). Ham okuması olan, bağlı ya da elle eklenmiş (envanter dışı) reader varsa hiçbir şey değişmez (hata).
    /// </summary>
    public void ClearPointComputer(int pointId, string computerName)
    {
        EnsureWritable();
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId) ?? throw new ArgumentException("Ölçüm noktası bulunamadı.");
        var info = GetComputers().FirstOrDefault(c => SameName(c.Name, computerName)) ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        bool isMain = info.Role == ComputerRole.Main;
        var here = Readers.Where(r => r.Config.PointId == pointId && !IsFileReader(r.Config) && SameComputer(r.Config, info.Name, isMain)).ToList();
        if (here.FirstOrDefault(r => InventoryKeyOf(r.Config) is null) is { } manual)
        {
            throw new InvalidOperationException($"\"{manual.Config.Name}\" elle eklenmiş reader; bu noktada bilgisayar değiştirmek için önce Reader Yönetimi'nden kaldırın.");
        }
        foreach (var r in here)
        {
            if (r.Session is not null) throw new InvalidOperationException($"\"{r.Config.Name}\" bağlı; önce bağlantıyı kesin.");
            if (Db.CountTagReadsForReader(r.Config.Id) > 0) throw new InvalidOperationException($"\"{r.Config.Name}\" ham okuma içeriyor; kaydı korunur, bilgisayar değiştirilemez.");
        }
        foreach (var r in here) DeleteReader(r.Config.Id);
        if (info.Stored && ComputerLinkedAt(info.Id, pointId)) RemoveComputerFromPoint(info.Id, pointId);
        _log.Info($"Revizyon 46: \"{point.Name}\" noktasında \"{info.Name}\" seçimi kaldırıldı ({here.Count} envanter reader'ı noktadan çıktı; bilgisayar kaydı korunur).");
        StructureChanged?.Invoke();
    }

    private bool ComputerLinkedAt(int computerId, int pointId) =>
        Db.GetComputers().FirstOrDefault(c => c.Id == computerId) is { } c && (c.PointId == pointId || ComputerPointLinks().Contains((computerId, pointId)));

    /// <summary>Reader kaydı bu bilgisayara mı ait (ana makinede boş ad da ana makinedir).</summary>
    private bool SameComputer(ReaderConfig c, string pcName, bool isMain) =>
        isMain ? ComputerKey(c).Length == 0 : ComputerKey(c) == pcName.Trim().ToLowerInvariant() && !SameName(MainComputerName(), pcName);
}
