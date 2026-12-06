using System.Text.Json;
using System.Text.Json.Serialization;

namespace Timing.Storage;

/// <summary>Revizyon 45: reader'ın merkeze ulaşma yolu. Şimdilik yalnızca bilgisayar üzerinden bağlantı desteklenir.</summary>
public enum DeviceLink
{
    /// <summary>Reader bir saha bilgisayarına / ana makineye bağlı (desteklenen yol).</summary>
    ViaComputer = 0,
    /// <summary>
    /// Reader bilgisayarsız, güvenli ağ (ör. SIM kartlı endüstriyel router) üzerinden doğrudan merkezi sunucuya bağlanacak. HAZIRLIK: model ve
    /// dosya biçimi bunu taşır; merkezi sunucu olmadığından atanamaz, bağlanılmaz, çalışıyor gibi gösterilmez.
    /// </summary>
    DirectNetwork = 1,
}

/// <summary>Envanterdeki bilgisayar. <paramref name="Address"/>: IP adresi ya da bağlantı kimliği; tanımlanmamışsa boş (sahte değer üretilmez).</summary>
/// <param name="Key">Kalıcı cihaz kimliği (ör. "PC04"); yarış kayıtları ada göre, envanter bu kimliğe göre eşleşir.</param>
/// <param name="ConnectionMethod">Bağlantı yöntemi (bilgi; ileride merkezi sunucu doldurur). Boş = tanımlanmadı.</param>
public sealed record InventoryComputer(string Key, string Name, string Address = "", string ConnectionMethod = "");

/// <summary>Envanterdeki reader. IP / port tanımlanmamışsa boş / 0 (sahte değer üretilmez).</summary>
/// <param name="Key">Kalıcı cihaz kimliği (ör. "RD03"); yarıştaki reader kaydının DeviceId'sinde "envanter:RD03" olarak tutulur.</param>
/// <param name="Computer">Reader'ın bağlı olduğu bilgisayar: envanter bilgisayar kimliği (ör. "PC03"), <see cref="DeviceInventory.MainOwnerKey"/> (ana makine) ya da boş
/// (henüz tanımlanmadı — her bilgisayarın listesinde görünür). Program bu bağı uydurmaz; merkezi sunucu / dosya belirler.</param>
public sealed record InventoryReader(string Key, string Name, string Ip = "", int Port = 0, DeviceLink Link = DeviceLink.ViaComputer, string ConnectionMethod = "",
    string Computer = "");

/// <summary>
/// Revizyon 45: yarışlardan bağımsız merkezi cihaz envanteri (bilgisayarlar ve reader'lar). Merkezi sunucu hazır olana kadar yerel JSON dosyasında
/// (uygulama verisi klasörü, <c>cihaz-envanteri.json</c>) tutulur; yarış dosyalarına yazılmaz. Başlangıç kapasitesi 20 bilgisayar ve 20 reader'dır;
/// dosyada daha fazla cihaz olabilir (<see cref="EnsureCapacity"/> ile büyütülür). Online / Offline durumu envanterde saklanmaz — çalışma anında
/// yalnızca gerçek bağlantıdan gelir. Bozuk dosya üzerine yazılmaz.
/// </summary>
public sealed class DeviceInventory
{
    public const string FileName = "cihaz-envanteri.json";
    public const int DefaultComputers = 20;
    public const int DefaultReaders = 20;

    public int Version { get; set; } = 1;
    public List<InventoryComputer> Computers { get; set; } = [];
    public List<InventoryReader> Readers { get; set; } = [];

    /// <summary>Envanter salt okunur mu (dosya okunamadı: üzerine yazılmaz).</summary>
    [JsonIgnore]
    public bool LoadFailed { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Revizyon 46: reader'ın ana makineye bağlı olduğunu belirten bilgisayar kimliği.</summary>
    public const string MainOwnerKey = "ANA";

    /// <summary>
    /// Revizyon 46: seçilen bilgisayarın reader listesi (filtre). <paramref name="computerKey"/>: envanter bilgisayar kimliği ya da
    /// <see cref="MainOwnerKey"/>. Önce o bilgisayara bağlı reader'lar, ardından bağı henüz tanımlanmamış (boş) reader'lar; başka bilgisayara bağlı
    /// reader'lar listelenmez.
    /// </summary>
    public IReadOnlyList<InventoryReader> ReadersFor(string computerKey) =>
    [
        .. Readers.Where(r => SameKey(r.Computer, computerKey)),
        .. Readers.Where(r => r.Computer.Trim().Length == 0),
    ];

    /// <summary>Reader envanterde başka bir bilgisayara bağlı mı (bağ boşsa her bilgisayarda kullanılabilir).</summary>
    public static bool BelongsElsewhere(InventoryReader reader, string computerKey) =>
        reader.Computer.Trim().Length > 0 && !SameKey(reader.Computer, computerKey);

    /// <summary>Envanterdeki bilgisayar kimliğinin görünen adı (ana makine için "Ana Makine").</summary>
    public string ComputerDisplay(string key) => SameKey(key, MainOwnerKey) ? "Ana Makine" : Computer(key)?.Name ?? key;

    public static string ComputerKey(int n) => $"PC{n:00}";
    public static string ReaderKey(int n) => $"RD{n:00}";

    /// <summary>Başlangıç envanteri: PC 01 … PC 20 ve Reader 01 … Reader 20; adresler boş.</summary>
    public static DeviceInventory CreateDefault()
    {
        var inv = new DeviceInventory();
        inv.EnsureCapacity(DefaultComputers, DefaultReaders);
        return inv;
    }

    /// <summary>Eksik numaralı cihazları ekler (var olan cihazlar ve adresleri değişmez). Kapasite artırmak için de kullanılır.</summary>
    public bool EnsureCapacity(int computers, int readers)
    {
        bool changed = false;
        for (int n = 1; n <= computers; n++)
        {
            string key = ComputerKey(n);
            if (Computers.Any(c => SameKey(c.Key, key))) continue;
            Computers.Add(new InventoryComputer(key, $"PC {n:00}"));
            changed = true;
        }
        for (int n = 1; n <= readers; n++)
        {
            string key = ReaderKey(n);
            if (Readers.Any(r => SameKey(r.Key, key))) continue;
            Readers.Add(new InventoryReader(key, $"Reader {n:00}"));
            changed = true;
        }
        if (changed) Sort();
        return changed;
    }

    public InventoryComputer? Computer(string key) => Computers.FirstOrDefault(c => SameKey(c.Key, key));

    public InventoryReader? Reader(string key) => Readers.FirstOrDefault(r => SameKey(r.Key, key));

    /// <summary>
    /// Dosyayı okur. Yoksa başlangıç envanteri oluşturulup yazılır. Bozuksa ya da kimlikler tekrarlıysa dosyaya DOKUNULMAZ; başlangıç envanteri
    /// bellekte kullanılır (<see cref="LoadFailed"/>) ve açıklama <paramref name="note"/> ile döner (günlüğe yazılmak için).
    /// </summary>
    public static DeviceInventory Load(string path, out string? note)
    {
        note = null;
        if (!File.Exists(path))
        {
            var created = CreateDefault();
            try
            {
                created.Save(path);
                note = $"Cihaz envanteri oluşturuldu: {path} ({DefaultComputers} bilgisayar, {DefaultReaders} reader; adresler boş).";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                note = $"Cihaz envanteri dosyası yazılamadı ({path}): {ex.Message}. Başlangıç envanteri bellekte kullanılıyor.";
            }
            return created;
        }
        try
        {
            var inv = JsonSerializer.Deserialize<DeviceInventory>(File.ReadAllText(path), JsonOptions) ?? throw new JsonException("boş dosya");
            inv.Computers = [.. inv.Computers.Where(c => c is not null)];
            inv.Readers = [.. inv.Readers.Where(r => r is not null).Select(r => r with { Ip = r.Ip ?? "", Computer = r.Computer ?? "", ConnectionMethod = r.ConnectionMethod ?? "" })];
            var problems = Validate(inv);
            if (problems.Count > 0) throw new JsonException(string.Join("; ", problems));
            if (inv.EnsureCapacity(DefaultComputers, DefaultReaders))
            {
                inv.Save(path);
                note = $"Cihaz envanterine eksik başlangıç cihazları eklendi: {path}.";
            }
            return inv;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var fallback = CreateDefault();
            fallback.LoadFailed = true;
            note = $"Cihaz envanteri okunamadı ({path}): {ex.Message}. Dosya değiştirilmedi; başlangıç envanteri (adresler boş) kullanılıyor.";
            return fallback;
        }
    }

    /// <summary>Envanterdeki biçim sorunları (boş / tekrar eden kimlik ya da ad, geçersiz port).</summary>
    public static IReadOnlyList<string> Validate(DeviceInventory inv)
    {
        var problems = new List<string>();
        void Unique<T>(IEnumerable<T> items, Func<T, string> key, string what)
        {
            foreach (var g in items.GroupBy(i => key(i).Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (g.Key.Length == 0) problems.Add($"boş {what}");
                else if (g.Count() > 1) problems.Add($"tekrar eden {what}: {g.Key}");
            }
        }
        Unique(inv.Computers, c => c.Key, "bilgisayar kimliği");
        Unique(inv.Computers, c => c.Name, "bilgisayar adı");
        Unique(inv.Readers, r => r.Key, "reader kimliği");
        Unique(inv.Readers, r => r.Name, "reader adı");
        foreach (var r in inv.Readers.Where(r => r.Port is < 0 or > 65535)) problems.Add($"{r.Name}: geçersiz port {r.Port}");
        foreach (var r in inv.Readers.Where(r => (r.Computer ?? "").Trim().Length > 0 && !SameKey(r.Computer!, MainOwnerKey) && inv.Computers.All(c => !SameKey(c.Key, r.Computer!))))
        {
            problems.Add($"{r.Name}: bilinmeyen bilgisayar kimliği \"{r.Computer}\"");
        }
        return problems;
    }

    /// <summary>Geçici dosyaya yazıp değiştirir (yarıda kesilirse eski envanter bozulmaz). Okunamamış dosyanın üzerine yazılmaz.</summary>
    public void Save(string path)
    {
        if (LoadFailed) throw new InvalidOperationException("Cihaz envanteri dosyası okunamadığı için üzerine yazılmaz.");
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private void Sort()
    {
        Computers = [.. Computers.OrderBy(c => c.Key.Length).ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase)];
        Readers = [.. Readers.OrderBy(r => r.Key.Length).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool SameKey(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
