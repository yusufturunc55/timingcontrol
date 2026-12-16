using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ybt.Agent.Core.Pairing;

/// <summary>
/// Revizyon 70: merkezi sunucuyla eşleştirme bilgisi (<c>Config\pairing.json</c>) — YALNIZCA gizli olmayan değerler: sunucu adresi, merkezi
/// bilgisayar kimliği / adı, Agent ID, eşleştirme zamanı, anahtar öneki. Cihaz anahtarının kendisi <see cref="Security.DeviceKeyStore"/>'da
/// (DPAPI, makine kapsamı) ayrı ve şifreli durur. Program güncellemesi / yeniden başlatma bu dosyaları silmez (veri klasörü korunur).
/// </summary>
public sealed class PairingInfo
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;
    public string ServerUrl { get; set; } = "";
    public string ComputerUid { get; set; } = "";
    public string ComputerName { get; set; } = "";
    public string AgentId { get; set; } = "";
    public DateTime PairedUtc { get; set; }
    public string KeyPrefix { get; set; } = "";
    public int HeartbeatSeconds { get; set; } = 10;

    /// <summary>Sunucu eşleştirmeyi iptal ettiyse (heartbeat 401) zamanı; cihaz anahtarı silinmiştir.</summary>
    public DateTime? RevokedUtc { get; set; }
}

public sealed record PairingLoad(PairingInfo? Info, string? Problem);

public static class PairingStore
{
    public static string File(AgentPaths paths) => Path.Combine(paths.Config, "pairing.json");

    /// <summary>Okur; yoksa null. Bozuk dosya DEĞİŞTİRİLMEZ (sorun metni döner; eşleştirilmemiş sayılır).</summary>
    public static PairingLoad Load(AgentPaths paths)
    {
        string file = File(paths);
        if (!System.IO.File.Exists(file)) return new(null, null);
        try
        {
            var info = JsonSerializer.Deserialize<PairingInfo>(System.IO.File.ReadAllText(file));
            return info is null || info.ComputerUid.Length == 0 ? new(null, "Eşleştirme dosyası boş ya da eksik.") : new(info, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(null, "Eşleştirme dosyası okunamadı: " + ex.Message);
        }
    }

    public static void Save(AgentPaths paths, PairingInfo info) => AtomicFile.WriteJson(File(paths), info);
}

/// <summary>Merkezin bu bilgisayara atadığı reader (gerçek bağlantı durumu <see cref="Readers.ReaderCard"/>).</summary>
/// <param name="TcpPort">Ham chip VERİ portu (boş = IPICO varsayılanı 10000).</param>
/// <param name="ControlPort">Revizyon 98: IPICO kontrol (saat) portu — saat okuma, NTP eşitleme, cihaz komutları. Boş (eski sunucu) = Agent varsayılanı 9999.</param>
/// <param name="DataPort">Revizyon 98: sunucunun varsayılanla doldurduğu veri portu (bilgi; karar <paramref name="TcpPort"/> ile).</param>
public sealed record AssignedReader(string DeviceUid, string Name, string Ip, int? TcpPort, string ConnectionMethod, string Description, string ConnectionStateName,
    int? ControlPort = null, int? DataPort = null);

public sealed record PairingResponse(string ComputerUid, string ComputerName, string AgentId, string DeviceKey, int HeartbeatSeconds);

public enum CentralCallState
{
    Ok,
    /// <summary>401: anahtar geçersiz / eşleştirme iptal edildi.</summary>
    Revoked,
    /// <summary>Sunucu isteği reddetti (400 / 403 / 429 …) — metin sunucunun Türkçe nedeni.</summary>
    Rejected,
    /// <summary>Ağ / zaman aşımı / sunucu hatası.</summary>
    Unreachable,
}

public sealed record CentralCall<T>(CentralCallState State, T? Value, string Message, int? HttpStatus, long ElapsedMs);

public sealed record HeartbeatReply(string? ComputerUid, string? ComputerName, bool? ComputerEnabled, int HeartbeatSeconds, long InventoryRevision, DateTime ServerUtc,
    string? RaceState = null, RaceTask? Task = null, int? ClockCheckSeconds = null, int? ClockToleranceMs = null,
    IReadOnlyList<RemoteCommandInfo>? Commands = null, PassedAthletesReply? PassedAthletes = null);

/// <summary>Revizyon 99: merkezin GEÇEN SPORCU sayımı (ana YBT.exe'nin doğrulanmış geçişlerinden; Agent hesaplamaz).</summary>
public sealed record PassedAthletesReply(int? Total, IReadOnlyList<PassedAthleteItemReply>? Items, DateTime SnapshotUtc, long Revision);

/// <summary>Revizyon 99: mesafe + mantıksal nokta yuvası (rol) başına geçen tekil sporcu; Count null = sayılamadı.</summary>
public sealed record PassedAthleteItemReply(string Distance, string Point, string Role, int Attempt, int? Count);

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin'den gelen önceden tanımlı YBT komutu (heartbeat yanıtıyla gelir; saha bilgisayarında port açılmaz).
/// Agent komutu yalnızca kendi izin listesindeyse ve sunucu "alındı" bildiriminde <c>execute: true</c> dönerse uygular.
/// </summary>
public sealed record RemoteCommandInfo(string Uid, string Command, string? ReaderUid, DateTime IssuedUtc, DateTime ExpiresUtc, bool Confirmed, string? RequestedBy);

/// <summary>Komut durum bildiriminin yanıtı: <see cref="Execute"/> yalnızca "received" için anlamlıdır.</summary>
public sealed record CommandReportReply(bool? Execute, bool? Ok, string? State);

/// <summary>
/// Revizyon 96 (2. aşama): heartbeat ile bildirilen sağlık bilgisi (sunucudaki DeviceHealthReport ile aynı alanlar). Ölçülemeyen değer null.
/// Gizli değer, chip ya da sporcu bilgisi İÇERMEZ.
/// </summary>
public sealed record HealthReport(string? OsVersion, string? AgentVersion, string? AgentRevision, string? ClientVersion, bool? ClientRunning, DateTime? ClientSeenUtc,
    string? ClientUser, bool ConsoleMode, string? ServiceName, double? CpuPercent, long? MemoryTotalMb, long? MemoryUsedMb, long? DiskTotalMb, long? DiskFreeMb,
    string? DiskDrive, DateTime? AgentStartedUtc, double? UptimeSeconds, IReadOnlyList<string>? PausedReaders);

/// <summary>Revizyon 71: Web Admin'de ETKİNLEŞTİRİLEN yarışta bu bilgisayara atanan saha görevi.</summary>
public sealed record RaceTask(string RaceUid, string RaceName, string? RaceDate, IReadOnlyList<string> Distances, IReadOnlyList<string> Points)
{
    /// <summary>Revizyon 73: merkezi yapılandırma revizyonu. Görev yerel diske kaydedilince bu sayıyla "alındı" onayı gönderilir.</summary>
    public int Revision { get; init; }

    /// <summary>Revizyon 73: hangi reader hangi kontrol noktasında (ham okumaya alındığı andaki nokta yazılır; sonradan değişmez).</summary>
    public IReadOnlyList<ReaderPoint>? ReaderPoints { get; init; }

    /// <summary>Revizyon 82: YBT.exe'nin verdiği resmi startlar (mesafe; <c>Group</c> doluysa yarış grubu). Yalnızca bilgi — Agent zamanlama yapmaz.</summary>
    public IReadOnlyList<OfficialStartInfo>? OfficialStarts { get; init; }

    /// <summary>Revizyon 84: mesafelerin güncel yarış denemesi (YBT.exe'de "Yarışı Sıfırla" ile artar). Yalnızca bilgi.</summary>
    public IReadOnlyList<DistanceAttempt>? Attempts { get; init; }

    /// <summary>
    /// Revizyon 103: bu bilgisayarın noktalarından geçen mesafeler (kimlik, Min Lap, ortak halı, resmi startlar, deneme, bu bilgisayarın nokta
    /// rolleri). Yerel GEÇEN SPORCU sayımının dayanağı; eski sunucu göndermez (null → yerel sayım yapılmaz).
    /// </summary>
    public IReadOnlyList<TaskDistance>? DistanceDefs { get; init; }

    /// <summary>Revizyon 103: merkezdeki chip listesinin bu bilgisayara özgü özeti (null = YBT.exe chip listesi göndermedi).</summary>
    public string? ChipMapHash { get; init; }
}

/// <summary>Revizyon 103: görevdeki mesafe. <paramref name="OfficialStart"/> / grup startları "yyyy-MM-ddTHH:mm:ss.fff" (yarış yerel saati).</summary>
public sealed record TaskDistance(string Uid, string Name, int MinLapSeconds, bool SharedStartFinish, string? OfficialStart, IReadOnlyList<TaskGroupStart>? GroupStarts,
    int Attempt, IReadOnlyList<TaskPoint>? Points);

public sealed record TaskGroupStart(string Name, string Start);

/// <summary>Revizyon 103: bu bilgisayarın mesafedeki nokta yuvası (ortak Start / Finish'te aynı nokta "start" ve "finish" rolüyle iki kez).</summary>
public sealed record TaskPoint(string Uid, string Role, string? Name = null);

/// <summary>Revizyon 103: merkezin verdiği chip listesi (yalnızca bu bilgisayarın görev mesafeleri). Ad / iletişim bilgisi YOK.</summary>
public sealed record ChipMapReply(string? RaceUid, string? Hash, IReadOnlyList<ChipMapAthlete>? Athletes);

/// <param name="Key">YBT'nin iç sporcu kimliği.</param>
/// <param name="Group">Resmi startı ayrı verilebilen yarış grubunun adı (yoksa null).</param>
public sealed record ChipMapAthlete(string Key, string DistanceUid, string? Group, IReadOnlyList<string> Chips);

/// <summary>Revizyon 103: heartbeat ile bildirilen YEREL geçen sporcu sayımı (yalnızca sayılar; chip / ad yok).</summary>
public sealed record PassedReport(string RaceUid, string Attempt, int? Total, IReadOnlyList<PassedReportItem> Items, DateTime ComputedUtc);

public sealed record PassedReportItem(string DistanceUid, string PointUid, string Role, int? Count, bool Started);

/// <summary>Revizyon 84: mesafe ve güncel yarış denemesi numarası.</summary>
public sealed record DistanceAttempt(string Distance, int Attempt);

public sealed record ReaderPoint(string ReaderUid, string PointUid);

/// <summary>Revizyon 82: resmi start ("yyyy-MM-ddTHH:mm:ss.fff", yarış yerel saati).</summary>
public sealed record OfficialStartInfo(string Distance, string? Group, string Start);

/// <summary>Revizyon 73: görevin yerel diske güvenle kaydedildiğinin onayı (yalnızca başarılı kayıttan sonra gönderilir).</summary>
public sealed record TaskAck(string RaceUid, int Revision);

public sealed record ReadersReply(string? ComputerUid, string? ComputerName, long InventoryRevision, IReadOnlyList<AssignedReader> Readers);

/// <summary>Revizyon 92: okuma gönderiminin yanıtı — kabul edilen (yeni ya da zaten kayıtlı) yerel numaralar ve reddedilenler (yeniden gönderilmez).</summary>
public sealed record ReadsReply(IReadOnlyList<long> Accepted, int Stored, IReadOnlyList<ReadRejection> Rejected);

public sealed record ReadRejection(long Id, string Reason);

/// <summary>Agent'ın kendini tanıttığı bilgiler (gizli değer yok).</summary>
public sealed record DeviceHello(string AgentId, string MachineName, string AgentVersion, IReadOnlyList<string> LocalIps, string OsVersion,
    IReadOnlyList<Readers.ReaderReport>? Readers = null, TaskAck? TaskAck = null, TransferReport? Transfer = null, HealthReport? Health = null,
    PassedReport? Passed = null);

/// <summary>
/// Revizyon 96: heartbeat ile bildirilen yerel aktarım sayaçları (o anki yarış görevi + denemesi; yerel veritabanından). Web Admin "Canlı Veriler"
/// bunları yalnızca gösterir. Chip / ham satır İÇERMEZ.
/// </summary>
public sealed record TransferReport(string RaceUid, string Attempt, long LocalTotal, long Sent, long Pending, long Rejected, DateTime? LastReadUtc,
    DateTime? LastTransferUtc, string Message);

/// <summary>
/// Revizyon 70: merkezi sunucunun cihaz uç noktaları (<c>/api/v1/device/pair|heartbeat|readers</c>). Adres kuralı <see cref="ServerAddressPolicy"/>
/// (üretimde HTTPS; HTTP yalnızca açıkça işaretlenmiş yerel geliştirme ağında). Yönlendirme izlenmez, çerez yok. Kod / anahtar günlüğe yazılmaz;
/// hata metnine yalnızca sunucunun nedeni girer. Hata fırlatmaz (iptal hariç).
/// </summary>
public static class CentralDeviceClient
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<CentralCall<PairingResponse>> PairAsync(string serverUrl, bool allowDevelopmentHttp, string code, DeviceHello hello, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<PairingResponse>(serverUrl, allowDevelopmentHttp, HttpMethod.Post, "api/v1/device/pair", null,
            new { code, hello.AgentId, hello.MachineName, hello.AgentVersion, hello.LocalIps, hello.OsVersion }, timeout, handler, ct);

    public static Task<CentralCall<HeartbeatReply>> HeartbeatAsync(string serverUrl, bool allowDevelopmentHttp, string deviceKey, DeviceHello hello, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<HeartbeatReply>(serverUrl, allowDevelopmentHttp, HttpMethod.Post, "api/v1/device/heartbeat", deviceKey, hello, timeout, handler, ct);

    public static Task<CentralCall<ReadersReply>> ReadersAsync(string serverUrl, bool allowDevelopmentHttp, string deviceKey, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<ReadersReply>(serverUrl, allowDevelopmentHttp, HttpMethod.Get, "api/v1/device/readers", deviceKey, null, timeout, handler, ct);

    /// <summary>Revizyon 103: bu bilgisayarın görev mesafelerinin sporcu ↔ chip listesi (yalnızca görevdeki özet değişince istenir).</summary>
    public static Task<CentralCall<ChipMapReply>> ChipMapAsync(string serverUrl, bool allowDevelopmentHttp, string deviceKey, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<ChipMapReply>(serverUrl, allowDevelopmentHttp, HttpMethod.Get, "api/v1/device/chip-map", deviceKey, null, timeout, handler, ct);

    /// <summary>Revizyon 92: ham chip okumalarını merkeze gönderir (aynı reader + aynı ham satır sunucuda tek kayıttır; yeniden gönderim güvenlidir).</summary>
    public static Task<CentralCall<ReadsReply>> SendReadsAsync(string serverUrl, bool allowDevelopmentHttp, string deviceKey, IReadOnlyList<PendingRead> reads, TimeSpan timeout,
        HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<ReadsReply>(serverUrl, allowDevelopmentHttp, HttpMethod.Post, "api/v1/device/reads", deviceKey,
            new
            {
                reads = reads.Select(r => new
                {
                    id = r.Id, raceUid = r.RaceUid, pointUid = r.PointUid, readerUid = r.ReaderKey, chip = r.Chip, readerTime = r.ReaderTime, rawLine = r.RawLine,
                    receivedUtc = r.ReceivedUtc,
                }),
            }, timeout, handler, ct);

    /// <summary>Revizyon 96 (2. aşama): uzaktan komutun durumunu / sonucunu bildirir (received / running / succeeded / failed).</summary>
    public static Task<CentralCall<CommandReportReply>> ReportCommandAsync(string serverUrl, bool allowDevelopmentHttp, string deviceKey, string uid, string state,
        string message, System.Text.Json.Nodes.JsonNode? result, TimeSpan timeout, HttpMessageHandler? handler = null, CancellationToken ct = default) =>
        SendAsync<CommandReportReply>(serverUrl, allowDevelopmentHttp, HttpMethod.Post, "api/v1/device/commands/" + Uri.EscapeDataString(uid), deviceKey,
            new { state, message, result }, timeout, handler, ct);

    private static async Task<CentralCall<T>> SendAsync<T>(string serverUrl, bool allowDevelopmentHttp, HttpMethod method, string path, string? bearer, object? body,
        TimeSpan timeout, HttpMessageHandler? handler, CancellationToken ct)
    {
        var check = ServerAddressPolicy.Check(serverUrl, allowDevelopmentHttp);
        if (!check.Valid) return new(CentralCallState.Rejected, default, check.Problem!, null, 0);
        var sw = Stopwatch.StartNew();
        using var client = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = timeout })
            : new HttpClient(handler, disposeHandler: false);
        client.Timeout = timeout;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("YBT-Agent/" + AgentVersion.Text);
        using var request = new HttpRequestMessage(method, new Uri(check.Address!, path));
        // Sunucunun değiştiren istek kuralı (Web Admin ile ortak): güvenlik üst bilgisi.
        request.Headers.Add("X-YBT-Istek", "1");
        if (bearer is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        // Gövde sabit uzunlukla (Content-Length) gönderilir — parça parça (chunked) aktarım bazı vekil / güvenlik cihazlarında sorun çıkarır.
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), Json), System.Text.Encoding.UTF8, "application/json");
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                try
                {
                    var value = JsonSerializer.Deserialize<T>(text, Json);
                    if (value is not null) return new(CentralCallState.Ok, value, "Tamam", code, sw.ElapsedMilliseconds);
                }
                catch (JsonException)
                {
                    // Aşağıda "YBT yanıtı değil" olarak döner.
                }
                return new(CentralCallState.Unreachable, default, $"Sunucu yanıtı anlaşılamadı (HTTP {code}); adres YBT.Server değil olabilir.", code, sw.ElapsedMilliseconds);
            }
            string reason = ErrorOf(text) ?? $"HTTP {code}";
            var state = response.StatusCode == HttpStatusCode.Unauthorized ? CentralCallState.Revoked
                : code >= 500 || ErrorOf(text) is null ? CentralCallState.Unreachable
                : CentralCallState.Rejected;
            return new(state, default, reason, code, sw.ElapsedMilliseconds);
        }
        catch (HttpRequestException ex)
        {
            return new(CentralCallState.Unreachable, default, "Sunucuya ulaşılamadı: " + ex.Message, null, sw.ElapsedMilliseconds);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(CentralCallState.Unreachable, default, $"Sunucu {timeout.TotalSeconds:0} sn içinde yanıt vermedi.", null, sw.ElapsedMilliseconds);
        }
    }

    private static string? ErrorOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetString()
                : null;
        }
        catch (JsonException)
        {
            // JSON olmayan hata yanıtı (ör. vekil sayfası): neden HTTP koduyla verilir.
            return null;
        }
    }

    /// <summary>Kullanıcının yazdığı kodun kaba biçim denetimi (asıl doğrulama sunucuda). Boş / çok uzun metin sunucuya gönderilmez.</summary>
    public static string? CodeProblem(string? code)
    {
        string s = new([.. (code ?? "").Where(ch => !char.IsWhiteSpace(ch) && ch != '-')]);
        if (s.Length == 0) return "Eşleştirme kodunu girin (Web Admin → Bilgisayarlar → Eşleştir).";
        if (s.Length != 8 || !s.All(char.IsAsciiLetterOrDigit)) return "Eşleştirme kodu 8 karakterdir (ör. ABCD-EFGH).";
        return null;
    }
}

/// <summary>Heartbeat durumu (Client'a gösterilir). Denenmemiş değer uydurulmaz.</summary>
public sealed record HeartbeatStatus(DateTime? LastAttemptUtc, DateTime? LastOkUtc, string Message, bool Online, int IntervalSeconds);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PairingStateKind
{
    NotPaired,
    Paired,
    /// <summary>Sunucu eşleştirmeyi kaldırdı (anahtar silindi) — yeni kod gerekir.</summary>
    Revoked,
    /// <summary>Eşleştirme başka bir sunucu adresi için yapılmış — bu adresle yeniden eşleştirin.</summary>
    ServerChanged,
    /// <summary>Eşleştirme bilgisi var ama cihaz anahtarı okunamıyor (başka makineden kopya / bozuk) — yeniden eşleştirin.</summary>
    KeyMissing,
}
