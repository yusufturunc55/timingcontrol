using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>Revizyon 96 (2. aşama): uzaktan komut durumları (Web Admin'de Türkçe adlarıyla).</summary>
public static class CommandStates
{
    public const string Pending = "pending";
    public const string Delivered = "delivered";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Timeout = "timeout";
    public const string Cancelled = "cancelled";

    public static bool IsActive(string s) => s is Pending or Delivered or Running;

    public static bool IsFinal(string s) => !IsActive(s);

    public static string Name(string s) => s switch
    {
        Pending => "Bekliyor",
        Delivered => "Cihaza ulaştı",
        Running => "Uygulanıyor",
        Succeeded => "Başarılı",
        Failed => "Başarısız",
        Timeout => "Zaman aşımı",
        Cancelled => "İptal edildi",
        _ => s,
    };
}

/// <summary>Komutun risk sınıfı: güvenli (okuma / sınama), riskli (ayrıntılı uyarı + açık onay), yarış sırasında yasak (onayla da uygulanmaz).</summary>
public enum CommandRisk
{
    Safe = 0,
    Risky = 1,
}

/// <summary>
/// Revizyon 96: önceden tanımlanmış ve yetkilendirilmiş YBT komutu. Agent YALNIZCA bu listedeki kodları kabul eder (kendi izin listesiyle de denetler);
/// serbest metin, PowerShell / CMD ya da betik çalıştırma YOKTUR.
/// </summary>
/// <param name="ForbiddenWhileRunning">Yarış sürerken (resmi start verilmiş) onay alınsa bile uygulanmaz.</param>
/// <param name="MaxExpiry">Çevrimdışı cihaz için en uzun geçerlilik (eski riskli komut sonradan kontrolsüz uygulanmasın).</param>
/// <param name="ExecutionGrace">Cihaz komutu aldıktan sonra sonuç bildirmesi için tanınan ek süre (bu da geçerse zaman aşımı).</param>
public sealed record CommandSpec(string Code, string Name, string Group, bool NeedsReader, CommandRisk Risk, bool ForbiddenWhileRunning, TimeSpan MaxExpiry,
    TimeSpan ExecutionGrace, string Warning);

public static class RemoteCommands
{
    private static readonly TimeSpan Short = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(3);

    public static readonly IReadOnlyList<CommandSpec> All =
    [
        new("reader.status", "Reader durumunu güncelle", "reader", true, CommandRisk.Safe, false, Long, Grace, ""),
        new("reader.connect", "Reader'a bağlan", "reader", true, CommandRisk.Safe, false, Short, Grace, ""),
        new("reader.disconnect", "Reader bağlantısını kes", "reader", true, CommandRisk.Risky, false, Short, Grace,
            "Bağlantı kesilince bu reader'dan chip okuması ALINMAZ; reader yeniden bağlanana kadar o noktada geçiş kaydı oluşmaz. Bağlantı, siz \"Reader'a bağlan\" diyene kadar kapalı kalır (Agent yeniden başlasa da)."),
        new("reader.reconnect", "Reader bağlantısını yeniden kur", "reader", true, CommandRisk.Risky, false, Short, Grace,
            "Bağlantı birkaç saniye kapanıp yeniden açılır; bu sürede reader'dan gelen okumalar Agent'a ulaşmayabilir."),
        new("reader.test-data", "Veri portunu test et", "reader", true, CommandRisk.Safe, false, Long, Grace, ""),
        new("reader.test-control", "Kontrol portunu test et", "reader", true, CommandRisk.Safe, false, Long, Grace, ""),
        new("reader.read-clock", "Reader saatini oku", "reader", true, CommandRisk.Safe, false, Long, Grace, ""),
        new("reader.sync-clock", "Reader saatini eşitle", "reader", true, CommandRisk.Risky, true, Short, Grace,
            "Reader saati NTP referansına göre DEĞİŞTİRİLİR (belgelenmiş setdate komutu). Yalnızca yarış öncesi / sonrası yapılır; yarış sürerken engellenir."),
        new("reader.last-reads", "Son chip okumalarını görüntüle", "reader", true, CommandRisk.Safe, false, Long, Grace, ""),
        new("ntp.check", "NTP saatini kontrol et", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.status", "Agent servis durumunu kontrol et", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.restart", "Agent servisini güvenli şekilde yeniden başlat", "agent", false, CommandRisk.Risky, false, Short, Grace,
            "Agent servisi düzgün kapatılıp Windows tarafından yeniden başlatılır (yaklaşık 5–15 sn). Bu sürede reader'lardan okuma ALINMAZ. Yerel chip kayıtları ve bekleyen veriler korunur."),
        new("agent.tasks", "Yarış görevlerini güncelle", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.resend", "Bekleyen verileri yeniden gönder", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.server-test", "Merkezi sunucu bağlantısını test et", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.network-test", "Ağ bağlantılarını test et", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.logs", "Log kayıtlarını getir", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("agent.versions", "Yazılım sürümlerini kontrol et", "agent", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("client.status", "Client durumunu kontrol et", "client", false, CommandRisk.Safe, false, Long, Grace, ""),
        new("client.open", "Client uygulamasını aç", "client", false, CommandRisk.Safe, false, Short, Grace, ""),
        new("client.restart", "Client uygulamasını yeniden başlat", "client", false, CommandRisk.Risky, false, Short, Grace,
            "Client penceresi kapanıp yeniden açılır. Chip okuma ve veri aktarımı Agent servisinde sürer; Client'ın yeniden başlaması veri toplamayı ETKİLEMEZ."),
    ];

    public static CommandSpec? Find(string? code) => All.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.Ordinal));
}

/// <summary>Kayıtlı uzaktan komut. <see cref="Args"/> ve <see cref="Result"/> JSON metni (gizli değer içermez).</summary>
public sealed record DeviceCommand(long Id, string Uid, string RequestId, long ComputerId, string ReaderUid, string Command, string Args, string State,
    DateTime CreatedUtc, string CreatedBy, string ClientIp, DateTime ExpiresUtc, DateTime? DeliveredUtc, DateTime? StartedUtc, DateTime? CompletedUtc,
    string Message, string Result, string RaceState, bool Confirmed);

/// <summary>Agent'ın son sağlık bildirimi (JSON metni; bilgisayar başına tek satır).</summary>
public sealed record DeviceHealthRecord(long ComputerId, DateTime ReportedUtc, string Content);

/// <summary>Agent'ın heartbeat ile bildirdiği sağlık bilgisi (Revizyon 96). Ölçülemeyen alan null kalır — değer uydurulmaz.</summary>
public sealed record DeviceHealthReport(string? OsVersion, string? AgentVersion, string? AgentRevision, string? ClientVersion, bool? ClientRunning,
    DateTime? ClientSeenUtc, string? ClientUser, bool ConsoleMode, string? ServiceName, double? CpuPercent, long? MemoryTotalMb, long? MemoryUsedMb,
    long? DiskTotalMb, long? DiskFreeMb, string? DiskDrive, DateTime? AgentStartedUtc, double? UptimeSeconds, IReadOnlyList<string>? PausedReaders = null);

/// <summary>Web Admin komut isteği. <see cref="RequestId"/> = tarayıcının ürettiği tekil kimlik (aynı istek iki kez gelirse tek komut).</summary>
public sealed record CommandRequest(string? RequestId, long ComputerId, string? ReaderUid, string? Command, bool Confirm, int? ExpiresSeconds, string? Reason = null);

/// <summary>Agent'ın komut durumu bildirimi: received / running / succeeded / failed.</summary>
public sealed record CommandReport(string? State, string? Message, JsonElement? Result);

/// <summary>Komut öncesi denetim sonucu (Web Admin onay penceresi bunu gösterir).</summary>
public sealed record CommandCheck(bool Allowed, bool NeedsConfirm, string? Blocker, IReadOnlyList<string> Warnings, string CommandName, string Target,
    string RaceState, int ExpiresSeconds);
