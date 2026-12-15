using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ybt.Server.Admin;

/// <summary>Bilgisayar formu.</summary>
public sealed record ComputerInput(string? Name, string? Address, string? Description);

/// <summary>Reader formu. <paramref name="TcpPort"/> null = girilmedi; <paramref name="ComputerId"/> null = atanmadı.</summary>
/// <param name="ControlPort">Revizyon 98: IPICO kontrol (saat) portu. Yeni reader'da boş = 9999; düzenlemede boş = mevcut değer korunur (eski istemciler).</param>
public sealed record ReaderInput(string? Name, string? Ip, int? TcpPort, long? ComputerId, ConnectionMethod Method, string? Description, int? ControlPort = null);

/// <summary>Bilgisayar + ona atanmış reader'lar (liste görünümü).</summary>
public sealed record ComputerView(Computer Computer, IReadOnlyList<Reader> Readers);

/// <summary>Reader + atandığı bilgisayar (liste görünümü).</summary>
public sealed record ReaderView(Reader Reader, Computer? Computer);

/// <summary>
/// Revizyon 58: YBT (Windows) yarış kurulum sihirbazına ileride aktarılacak envanter anlık görüntüsü. <see cref="ContentSha256"/> içerik özetidir:
/// istemci görüntüyü yerel olarak saklayıp sunucuya erişilemediğinde "önceden doğrulanmış yapılandırma" olarak kullanabilir (özet tutarsa).
/// Bağlantı durumu / son görülme taşımaz (çalışma anı bilgisi; envanter değil).
/// </summary>
public sealed record InventorySnapshot(int Schema, long Revision, DateTime GeneratedUtc, string ContentSha256,
    IReadOnlyList<SnapshotComputer> Computers, IReadOnlyList<SnapshotReader> Readers);

public sealed record SnapshotComputer(string DeviceUid, string Name, string Address, bool Enabled, string Description);

/// <param name="TcpPort">Ham chip veri portu (eski ad; eski istemciler için korunur). Boş = IPICO varsayılanı.</param>
/// <param name="DataPort">Revizyon 98: ham chip veri portu (boş kayıtta varsayılan 10000 yazılır).</param>
/// <param name="ControlPort">Revizyon 98: IPICO kontrol (saat) portu.</param>
public sealed record SnapshotReader(string DeviceUid, string Name, string Ip, int? TcpPort, string? ComputerUid, string ConnectionMethod, bool Enabled, string Description,
    int DataPort, int ControlPort);

/// <summary>
/// Revizyon 58: merkezi cihaz envanteri (bilgisayarlar, reader'lar) — doğrulama, işlem kaydı, iyimser eşzamanlılık (satır sürümü). Silme YOKTUR
/// (devre dışı bırakılır). Bağlantı durumu, son bağlantı ve saat eşitleme yalnızca gösterilir; bu revizyonda hiçbir bileşen bunları yazmaz
/// (doğrulanmamış bağlantı "bağlı" gösterilmez). Cihaz sayısı sınırsızdır; başlangıçta 20 + 20 kayıt alanı migration ile gelir.
/// Windows YBT'nin yerel cihaz envanterine (cihaz-envanteri.json) ve yarış SQLite dosyalarına DOKUNMAZ.
/// </summary>
public sealed partial class InventoryService(IAdminStore store, TimeProvider time)
{
    public const int SnapshotSchema = 1;
    /// <summary>Revizyon 92: IPICO belgelenmiş kontrol portu (saat komutları) ve ham chip veri portunun varsayılanı (Agent ile aynı).</summary>
    public const int IpicoControlPort = 9999, IpicoDataPort = 10000;
    public const int MaxName = 64;
    public const int MaxDescription = 500;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ===================================================================== görünümler

    public async Task<IReadOnlyList<ComputerView>> ListComputersAsync(CancellationToken ct)
    {
        var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
        var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
        return [.. computers.Select(c => new ComputerView(c, [.. readers.Where(r => r.ComputerId == c.Id)]))];
    }

    public async Task<IReadOnlyList<ReaderView>> ListReadersAsync(CancellationToken ct)
    {
        var computers = (await store.ListComputersAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id);
        var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
        return [.. readers.Select(r => new ReaderView(r, r.ComputerId is { } id && computers.TryGetValue(id, out var c) ? c : null))];
    }

    // ===================================================================== bilgisayarlar

    public async Task<Computer> CreateComputerAsync(Actor actor, ComputerInput input, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var (name, address, description) = ValidateComputer(input);
        var now = Now;
        var c = new Computer(0, name, NewDeviceUid(), address, description, true, DeviceState.Unknown, null, 1, now, now);
        return await store.SaveComputerAsync(c, Audit(actor, "bilgisayar-eklendi", name, $"Adres: {Show(address)}; açıklama: {Show(description)}", now), ct).ConfigureAwait(false);
    }

    public async Task<Computer> UpdateComputerAsync(Actor actor, long id, ComputerInput input, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetComputerAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        var (name, address, description) = ValidateComputer(input);
        var changes = Changes(("Ad", old.Name, name), ("Adres", old.Address, address), ("Açıklama", old.Description, description));
        if (changes.Length == 0 && old.RowVersion == rowVersion) return old;
        var now = Now;
        return await store.SaveComputerAsync(old with { Name = name, Address = address, Description = description, RowVersion = rowVersion, UpdatedUtc = now },
            Audit(actor, "bilgisayar-guncellendi", old.Name, changes.Length == 0 ? "Değişiklik yok." : changes, now), ct).ConfigureAwait(false);
    }

    /// <summary>Devre dışı bırakma / etkinleştirme. Atanmış reader'lar bağını korur (silinmez); devre dışı bilgisayara yeni reader atanamaz.</summary>
    public async Task<Computer> SetComputerEnabledAsync(Actor actor, long id, bool enabled, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetComputerAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        if (old.Enabled == enabled) return old;
        await RaceService.EnsureNotRunningAsync(store, [id], ct).ConfigureAwait(false);
        int assigned = (await store.ListReadersAsync(ct).ConfigureAwait(false)).Count(r => r.ComputerId == id && r.Enabled);
        var now = Now;
        string detail = enabled ? "Etkinleştirildi." : assigned > 0 ? $"Devre dışı bırakıldı; {assigned} etkin reader bağını korur." : "Devre dışı bırakıldı.";
        return await store.SaveComputerAsync(old with { Enabled = enabled, RowVersion = rowVersion, UpdatedUtc = now },
            Audit(actor, enabled ? "bilgisayar-etkinlestirildi" : "bilgisayar-devre-disi", old.Name, detail, now), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Revizyon 59: silme. YALNIZCA hiç bağlanmamış (son bağlantı yok) ve kendisine reader atanmamış bilgisayar silinir; bağlantı geçmişi olan
    /// cihaz silinmez, devre dışı bırakılır (geçmiş kayıtlar korunur). İşlem kaydına cihazın bütün bilgileri yazılır.
    /// </summary>
    public async Task DeleteComputerAsync(Actor actor, long id, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetComputerAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        if (old.LastSeenUtc is not null) throw new AdminValidationException("Bu bilgisayar sunucuya bağlanmış; geçmişi korunmak için silinemez. Devre dışı bırakın.");
        if ((await store.ListRaceAssignmentsAsync(ct).ConfigureAwait(false)).Any(a => a.ComputerId == id))
            throw new AdminValidationException("Bu bilgisayar bir yarışta kontrol noktasına atanmış. Önce Yarışlar ekranından atamayı kaldırın.");
        var assigned = (await store.ListReadersAsync(ct).ConfigureAwait(false)).Where(r => r.ComputerId == id).Select(r => r.Name).ToList();
        if (assigned.Count > 0)
        {
            throw new AdminValidationException($"Bu bilgisayara bağlı reader var ({string.Join(", ", assigned)}). Önce reader'ları başka bilgisayara alın ya da silin.");
        }
        var now = Now;
        await store.DeleteComputerAsync(id, rowVersion, Audit(actor, "bilgisayar-silindi", old.Name,
            $"Cihaz kimliği: {old.DeviceUid}; adres: {Show(old.Address)}; açıklama: {Show(old.Description)}; durum: {(old.Enabled ? "etkin" : "devre dışı")}", now), ct).ConfigureAwait(false);
    }

    private static (string Name, string Address, string Description) ValidateComputer(ComputerInput input)
    {
        string name = ValidName(input.Name, "Bilgisayar adı");
        string address = AuthService.Clean(input.Address, 253, "Adres");
        bool numeric = address.All(ch => char.IsAsciiDigit(ch) || ch == '.');
        if (address.Length > 0 && !IsIpAddress(address) && (numeric || !HostName().IsMatch(address)))
        {
            throw new AdminValidationException("Adres geçerli bir IP adresi ya da ana makine adı olmalı (boş bırakılabilir).");
        }
        return (name, address, AuthService.Clean(input.Description, MaxDescription, "Açıklama"));
    }

    // ===================================================================== reader'lar

    public async Task<Reader> CreateReaderAsync(Actor actor, ReaderInput input, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var v = await ValidateReaderAsync(input, null, enabled: true, ct).ConfigureAwait(false);
        await RaceService.EnsureNotRunningAsync(store, [input.ComputerId], ct).ConfigureAwait(false);
        var now = Now;
        var r = new Reader(0, v.Name, NewDeviceUid(), v.Ip, input.TcpPort, input.ComputerId, input.Method, DeviceState.Unknown, ClockSyncState.Unknown, null,
            v.Description, true, 1, now, now) { ControlPort = v.ControlPort };
        return await store.SaveReaderAsync(r, Audit(actor, "reader-eklendi", v.Name,
            $"IP: {Show(v.Ip)}; veri portu: {Show(input.TcpPort)}; kontrol portu: {v.ControlPort}; bilgisayar: {Show(v.ComputerName)}; yöntem: {AdminCodes.MethodName(input.Method)}", now), ct).ConfigureAwait(false);
    }

    public async Task<Reader> UpdateReaderAsync(Actor actor, long id, ReaderInput input, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetReaderAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Reader bulunamadı.");
        var v = await ValidateReaderAsync(input, old, old.Enabled, ct).ConfigureAwait(false);
        var computers = (await store.ListComputersAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.Id);
        string oldComputer = old.ComputerId is { } oc && computers.TryGetValue(oc, out var o) ? o.Name : "";
        if (old.ComputerId != input.ComputerId || old.Ip != v.Ip || old.TcpPort != input.TcpPort || old.ControlPort != v.ControlPort || old.Method != input.Method)
            await RaceService.EnsureNotRunningAsync(store, [old.ComputerId, input.ComputerId], ct).ConfigureAwait(false);
        var changes = Changes(("Ad", old.Name, v.Name), ("IP", old.Ip, v.Ip), ("Veri portu", Show(old.TcpPort), Show(input.TcpPort)),
            ("Kontrol portu", old.ControlPort.ToString(CultureInfo.InvariantCulture), v.ControlPort.ToString(CultureInfo.InvariantCulture)), ("Bilgisayar", oldComputer, v.ComputerName),
            ("Yöntem", AdminCodes.MethodName(old.Method), AdminCodes.MethodName(input.Method)), ("Açıklama", old.Description, v.Description));
        if (changes.Length == 0 && old.RowVersion == rowVersion) return old;
        var now = Now;
        return await store.SaveReaderAsync(old with
        {
            Name = v.Name, Ip = v.Ip, TcpPort = input.TcpPort, ControlPort = v.ControlPort, ComputerId = input.ComputerId, Method = input.Method, Description = v.Description,
            RowVersion = rowVersion, UpdatedUtc = now,
        }, Audit(actor, "reader-guncellendi", old.Name, changes.Length == 0 ? "Değişiklik yok." : changes, now), ct).ConfigureAwait(false);
    }

    public async Task<Reader> SetReaderEnabledAsync(Actor actor, long id, bool enabled, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetReaderAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Reader bulunamadı.");
        if (old.Enabled == enabled) return old;
        await RaceService.EnsureNotRunningAsync(store, [old.ComputerId], ct).ConfigureAwait(false);
        if (enabled)
        {
            // Etkinleştirilen reader'ın adresi başka etkin reader'la çakışmamalı.
            await ValidateReaderAsync(new ReaderInput(old.Name, old.Ip, old.TcpPort, old.ComputerId, old.Method, old.Description, old.ControlPort), old, enabled: true, ct, checkComputer: false).ConfigureAwait(false);
        }
        var now = Now;
        return await store.SaveReaderAsync(old with { Enabled = enabled, RowVersion = rowVersion, UpdatedUtc = now },
            Audit(actor, enabled ? "reader-etkinlestirildi" : "reader-devre-disi", old.Name, enabled ? "Etkinleştirildi." : "Devre dışı bırakıldı.", now), ct).ConfigureAwait(false);
    }

    /// <summary>Revizyon 59: hiç bağlanmamış reader'ı siler (bağlantı geçmişi olan reader devre dışı bırakılır).</summary>
    public async Task DeleteReaderAsync(Actor actor, long id, int rowVersion, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        var old = await store.GetReaderAsync(id, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Reader bulunamadı.");
        if (old.LastSeenUtc is not null) throw new AdminValidationException("Bu reader sunucuya bağlanmış; geçmişi korunmak için silinemez. Devre dışı bırakın.");
        string computer = old.ComputerId is { } cid ? (await store.GetComputerAsync(cid, ct).ConfigureAwait(false))?.Name ?? "" : "";
        var now = Now;
        await store.DeleteReaderAsync(id, rowVersion, Audit(actor, "reader-silindi", old.Name,
            $"Cihaz kimliği: {old.DeviceUid}; IP: {Show(old.Ip)}; veri portu: {Show(old.TcpPort)}; kontrol portu: {old.ControlPort}; bilgisayar: {Show(computer)}; yöntem: {AdminCodes.MethodName(old.Method)}", now), ct).ConfigureAwait(false);
    }

    private sealed record ValidReader(string Name, string Ip, string Description, string ComputerName, int ControlPort);

    private async Task<ValidReader> ValidateReaderAsync(ReaderInput input, Reader? old, bool enabled, CancellationToken ct, bool checkComputer = true)
    {
        string name = ValidName(input.Name, "Reader adı");
        string ip = AuthService.Clean(input.Ip, 45, "IP adresi");
        if (ip.Length > 0)
        {
            if (!IsIpAddress(ip)) throw new AdminValidationException("IP adresi geçerli değil (ör. IPv4 dört bölümlü sayı). Henüz bilinmiyorsa boş bırakın.");
            var parsed = IPAddress.Parse(ip);
            if (parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.IPv6Any) || parsed.Equals(IPAddress.Broadcast) || IsMulticast(parsed))
            {
                throw new AdminValidationException("Bu IP adresi bir cihaz adresi olamaz (0.0.0.0, yayın ya da çoklu yayın adresi).");
            }
        }
        if (input.TcpPort is { } port && port is < 1 or > 65535) throw new AdminValidationException("Veri portu 1–65535 arasında olmalı (boş = IPICO varsayılanı 10000).");
        // Revizyon 98: kontrol (saat) portu ayrı alan. Yeni reader'da boş = IPICO varsayılanı; düzenlemede boş = mevcut değer (alanı bilmeyen eski istemci).
        int controlPort = input.ControlPort ?? old?.ControlPort ?? IpicoControlPort;
        if (controlPort is < 1 or > 65535) throw new AdminValidationException("Kontrol portu 1–65535 arasında olmalı (IPICO varsayılanı 9999).");
        if ((input.TcpPort ?? IpicoDataPort) == controlPort)
            throw new AdminValidationException($"Veri portu ile kontrol portu aynı olamaz ({controlPort}). Chip okumaları veri portundan (IPICO {IpicoDataPort}), saat komutları kontrol portundan (IPICO {IpicoControlPort}) yapılır.");
        // Revizyon 92: bu alan HAM CHIP VERİ portudur. 9999 IPICO kontrol (saat) portudur — oraya bağlanan Agent "bağlı" görünür ama chip okuması hiç gelmez.
        if (input.TcpPort == IpicoControlPort)
            throw new AdminValidationException($"{IpicoControlPort} IPICO kontrol (saat) portudur; chip verisi bu porttan gelmez. Ham veri portunu girin (IPICO varsayılanı {IpicoDataPort}) ya da boş bırakın.");
        if (!Enum.IsDefined(input.Method)) throw new AdminValidationException("Bağlantı yöntemi geçersiz.");
        string description = AuthService.Clean(input.Description, MaxDescription, "Açıklama");

        string computerName = "";
        if (input.ComputerId is { } cid)
        {
            var computer = await store.GetComputerAsync(cid, ct).ConfigureAwait(false) ?? throw new AdminValidationException("Seçilen bilgisayar bulunamadı.");
            bool newlyAssigned = old?.ComputerId != cid;
            if (checkComputer && newlyAssigned && !computer.Enabled) throw new AdminValidationException($"\"{computer.Name}\" devre dışı; devre dışı bilgisayara reader atanamaz.");
            computerName = computer.Name;
        }
        if (input.Method == ConnectionMethod.FieldComputer && input.ComputerId is null)
        {
            throw new AdminValidationException("\"Saha bilgisayarı üzerinden\" yönteminde bağlı olduğu bilgisayar seçilmelidir.");
        }
        // Revizyon 60: reader IP'si yerel ağ adresidir — farklı bilgisayarların arkasındaki reader'lar AYNI IP:port'u kullanabilir (her saha
        // bilgisayarının kendi ağı). Çakışma yalnızca AYNI bilgisayarda (ya da ikisi de bilgisayarsız) aranır. IP cihaz kimliği değildir.
        if (enabled && ip.Length > 0 && input.TcpPort is { } p)
        {
            var clash = (await store.ListReadersAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(r => r.Id != old?.Id && r.Enabled && r.TcpPort == p && SameIp(r.Ip, ip) && r.ComputerId == input.ComputerId);
            if (clash is not null)
            {
                throw new AdminValidationException(input.ComputerId is null
                    ? $"{ip}:{p} adresi bilgisayarsız \"{clash.Name}\" reader'ında kullanılıyor."
                    : $"{ip}:{p} adresi aynı bilgisayardaki \"{clash.Name}\" reader'ında kullanılıyor.");
            }
        }
        return new ValidReader(name, ip, description, computerName, controlPort);
    }

    // ===================================================================== YBT entegrasyonu

    /// <summary>Envanterin anlık görüntüsü (yalnızca okur). Özet, istemcinin sakladığı kopyayı doğrulaması içindir.</summary>
    public async Task<InventorySnapshot> SnapshotAsync(CancellationToken ct)
    {
        long revision = await store.GetInventoryRevisionAsync(ct).ConfigureAwait(false);
        var computers = await store.ListComputersAsync(ct).ConfigureAwait(false);
        var readers = await store.ListReadersAsync(ct).ConfigureAwait(false);
        var uid = computers.ToDictionary(c => c.Id, c => c.DeviceUid);
        var sc = computers.OrderBy(c => c.Id).Select(c => new SnapshotComputer(c.DeviceUid, c.Name, c.Address, c.Enabled, c.Description)).ToList();
        var sr = readers.OrderBy(r => r.Id).Select(r => new SnapshotReader(r.DeviceUid, r.Name, r.Ip, r.TcpPort,
            r.ComputerId is { } id && uid.TryGetValue(id, out var u) ? u : null, AdminCodes.Code(r.Method), r.Enabled, r.Description, r.DataPort, r.ControlPort)).ToList();
        return new InventorySnapshot(SnapshotSchema, revision, Now, ContentHash(revision, sc, sr), sc, sr);
    }

    /// <summary>İçerik özeti: şema + revizyon + cihazların sabit sıralı JSON'u (oluşturma zamanı dahil değil).</summary>
    public static string ContentHash(long revision, IReadOnlyList<SnapshotComputer> computers, IReadOnlyList<SnapshotReader> readers)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { schema = SnapshotSchema, revision, computers, readers });
        return Convert.ToHexStringLower(SHA256.HashData(json));
    }

    // ===================================================================== yardımcılar

    public static string NewDeviceUid() => Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);

    private static string ValidName(string? value, string label)
    {
        string v = AuthService.Clean(value, MaxName, label);
        if (v.Length == 0) throw new AdminValidationException($"{label} boş olamaz.");
        return v;
    }

    /// <summary>Katı IP denetimi: IPv4 tam dört bölüm (ör. "10" ya da "10.1" kabul edilmez), IPv6 standart biçim.</summary>
    public static bool IsIpAddress(string text)
    {
        if (!IPAddress.TryParse(text, out var ip)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            string[] parts = text.Split('.');
            return parts.Length == 4 && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit));
        }
        return ip.AddressFamily == AddressFamily.InterNetworkV6 && text.Contains(':', StringComparison.Ordinal);
    }

    private static bool IsMulticast(IPAddress ip) =>
        ip.AddressFamily == AddressFamily.InterNetwork ? ip.GetAddressBytes()[0] is >= 224 and <= 239 : ip.IsIPv6Multicast;

    private static bool SameIp(string a, string b) =>
        IPAddress.TryParse(a, out var x) && IPAddress.TryParse(b, out var y) && x.Equals(y);

    private static AuditEntry Audit(Actor actor, string action, string target, string detail, DateTime at) =>
        new(0, at, actor.UserName, action, target, detail, actor.ClientIp, true);

    private static string Show(object? value) => value is null || (value is string s && s.Length == 0) ? "—" : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    private static string Changes(params (string Label, string Old, string New)[] fields) =>
        string.Join("; ", fields.Where(f => f.Old != f.New).Select(f => $"{f.Label}: {Show(f.Old)} → {Show(f.New)}"));

    [GeneratedRegex(@"^(?=.{1,253}$)[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$")]
    private static partial Regex HostName();
}
