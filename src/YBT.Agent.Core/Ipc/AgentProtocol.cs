using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ybt.Agent.Core.Ipc;

/// <summary>
/// Revizyon 62: Client ↔ Agent yerel IPC sözleşmesi (named pipe, satır başına bir UTF-8 JSON ileti, en çok 64 KB).
/// Client hiçbir arka plan işini kendisi YAPMAZ; durum, sağlık denetimi, ayar yazımı Agent'tan istenir. Ayar değiştiren işlemler
/// (<see cref="AgentOps.IsAdministrative"/>) yalnızca yönetici olarak (yükseltilmiş) çalışan Client'tan kabul edilir.
/// </summary>
public static class AgentOps
{
    public const string Ping = "ping";
    public const string Status = "status";
    public const string TestServer = "test-server";
    public const string Logs = "logs";
    public const string SetServer = "set-server";
    public const string CompleteSetup = "complete-setup";

    /// <summary>Revizyon 70: tek kullanımlık kodla merkezi sunucuya güvenli eşleştirme (yönetim işlemi).</summary>
    public const string Pair = "pair";

    public static bool IsAdministrative(string op) => op is SetServer or CompleteSetup or Pair;

    /// <summary>Yönetim işlemi yetkisiz çağırandan geldiğinde Agent'ın yanıtı (Client bu metne göre Windows izni ister).</summary>
    public const string AdminRequired = "Bu işlem yönetici yetkisi ister. YBT Client Windows izni isteyecektir (UAC).";

    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>Varsayılan boru adı (testler / yalıtılmış kurulum başka ad verir).</summary>
    public const string DefaultPipeName = "YBT.Agent.v1";
}

public sealed record AgentRequest(string Op, JsonObject? Args = null);

public sealed record AgentResponse(bool Ok, string? Error, JsonNode? Data)
{
    public static AgentResponse Success(object? data) => new(true, null, data is null ? null : JsonSerializer.SerializeToNode(data, IpcJson.Options));

    public static AgentResponse Fail(string error) => new(false, error, null);

    public T? DataAs<T>() => Data is null ? default : Data.Deserialize<T>(IpcJson.Options);
}

public static class IpcJson
{
    /// <summary>Web varsayılanları + durum adları metin olarak (betik / günlük okunabilirliği; iki uç da aynı ayarı kullanır).</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
}

/// <summary>Agent'ın gerçek durumu. Geliştirilmemiş alanlar (reader, aktarım) <see cref="ReadersImplemented"/> / <see cref="TransferImplemented"/> false.</summary>
public sealed record AgentStatus
{
    public string AgentId { get; init; } = "";
    public string IdentityState { get; init; } = "";
    public string IdentityMessage { get; init; } = "";
    public string WindowsComputerName { get; init; } = "";

    /// <summary>Merkezde eşleştirilmiş bilgisayar adı — eşleştirme olmadan HER ZAMAN null.</summary>
    public string? CentralComputerName { get; init; }

    /// <summary>Revizyon 70: merkezi bilgisayar kimliği (eşleştirilmişse).</summary>
    public string? CentralComputerUid { get; init; }

    public DateTime? PairedUtc { get; init; }

    /// <summary>Eşleştirmenin yapıldığı sunucu adresi.</summary>
    public string? PairedServerUrl { get; init; }

    /// <summary>Revizyon 70: son heartbeat (gerçek deneme sonucu; denenmemişse null).</summary>
    public Pairing.HeartbeatStatus? Heartbeat { get; init; }

    /// <summary>Revizyon 70: merkezin bu bilgisayara atadığı reader'lar (fiziksel bağlantısı DOĞRULANMADI). Null = henüz alınmadı.</summary>
    public IReadOnlyList<Pairing.AssignedReader>? AssignedReaders { get; init; }

    public DateTime? AssignedReadersUtc { get; init; }

    /// <summary>Eşleştirme durumuyla ilgili sorun / açıklama (ör. iptal, anahtar okunamadı).</summary>
    public string? PairingMessage { get; init; }

    /// <summary>Son eşleştirme denemesinin hata nedeni (kod içermez). Yükseltilmiş yardımcı yalnızca çıkış kodu döndüğü için Client nedeni buradan okur.</summary>
    public string? LastPairingError { get; init; }

    public IReadOnlyList<NetworkAddress> Addresses { get; init; } = [];
    public string ServerUrl { get; init; } = "";
    public bool AllowDevelopmentHttp { get; init; }
    public ServerHealthResult? LastHealth { get; init; }

    /// <summary>Revizyon 70: <see cref="Pairing.PairingStateKind"/> adı. Bilgisayar adı / IP eşleşmesiyle yetkilendirme YAPILMAZ.</summary>
    public string PairingState { get; init; } = "NotPaired";

    public string AgentVersion { get; init; } = "";
    public string? AgentRevision { get; init; }
    public bool ConsoleMode { get; init; }
    public string ServiceName { get; init; } = "";
    public DateTime AgentStartedUtc { get; init; }
    public double MachineUptimeSeconds { get; init; }
    public DateTime MachineTimeUtc { get; init; }
    public string TimeZone { get; init; } = "";

    /// <summary>Windows Saat (W32Time) servisinin durumu; eşitleme doğruluğu henüz denetlenmez.</summary>
    public string TimeServiceState { get; init; } = "";

    public string DataFolder { get; init; } = "";
    public LocalStoreInfo? Store { get; init; }
    public string? ConfigProblem { get; init; }
    public DateTime? SetupCompletedUtc { get; init; }
    public bool ReadersImplemented { get; init; }
    public bool TransferImplemented { get; init; }
}

/// <summary>Revizyon 70: <see cref="AgentOps.Pair"/> bağımsız değişkeni (kod; günlüğe yazılmaz).</summary>
public sealed record PairArgs(string Code);

/// <summary><see cref="AgentOps.SetServer"/> / <see cref="AgentOps.TestServer"/> bağımsız değişkenleri.</summary>
public sealed record ServerArgs(string Url, bool AllowDevelopmentHttp);
