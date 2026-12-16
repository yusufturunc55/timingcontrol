namespace Ybt.Server.Admin;

/// <summary>Revizyon 71: merkezi yarış kaydının durumu. Görev yalnızca <see cref="Active"/> / <see cref="Running"/> yarıştan verilir.</summary>
public enum RaceState
{
    /// <summary>YBT.exe'den aktarıldı; hiçbir saha bilgisayarını etkilemez.</summary>
    Stored = 0,
    /// <summary>Yönetici etkinleştirdi; atanmış bilgisayarlar görevi alır. Yarış henüz başlamadı.</summary>
    Active = 1,
    /// <summary>Yarış sürüyor: aktarım, atama, reader değişikliği ve reader saati değiştirme ENGELLİ.</summary>
    Running = 2,
    Finished = 3,
}

public sealed record RacePointDef(string Uid, string Name, string Role, double Meters);

/// <param name="OfficialStart">Revizyon 73: YBT.exe'de verilmiş resmi start (yerel saat metni; yoksa null). Yalnızca bilgi.</param>
public sealed record RaceDistanceDef(string Uid, string Name, double Meters, IReadOnlyList<RacePointDef> Points, bool SharedStartFinish = false, string? OfficialStart = null)
{
    /// <summary>Revizyon 82: mesafedeki yarış gruplarının resmi startları (yalnızca YBT.exe bildirir; boşsa JSON'a yazılmaz — eski tanımlar ve özetler değişmez).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RaceGroupStart>? GroupStarts { get; init; }

    /// <summary>Revizyon 84: yarış denemesi numarası (0 / 1 = ilk deneme; "Yarışı Sıfırla" her seferinde artırır). Varsayılanda JSON'a yazılmaz.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Attempt { get; init; }

    /// <summary>Revizyon 84: sıfırlanan denemelerin resmi startları (silinmez; geçmiş).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RaceStartHistory>? StartHistory { get; init; }

    /// <summary>
    /// Revizyon 103: En Kısa Geçerli Derece (Min Lap, saniye). Saha Agent'ı ortak Start / Finish halısında START ile FINISH geçişini bununla ayırır.
    /// 0 = tanımsız / eski YBT.exe (JSON'a yazılmaz — eski tanımların özeti değişmez).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MinLapSeconds { get; init; }
}

/// <summary>Revizyon 73: YBT.exe'deki cihaz görevi. <paramref name="ComputerUid"/> boş = ana makine (sunucudan bağımsız). Reader <c>Uid</c> boş = merkezi envanterde değil.</summary>
public sealed record RacePlanItem(string PointUid, string ComputerUid, string ComputerName, IReadOnlyList<RacePlanReader> Readers);

public sealed record RacePlanReader(string Uid, string Name);

public sealed record RaceDefinition(IReadOnlyList<RaceDistanceDef> Distances, IReadOnlyList<RacePlanItem>? Plan = null)
{
    /// <summary>Fiziksel nokta başına tek kayıt (bir nokta birden çok mesafede olabilir).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<RacePointDef> Points => Distances.SelectMany(d => d.Points).DistinctBy(p => p.Uid, StringComparer.Ordinal);
}

/// <summary>Merkezi yarış. <paramref name="RaceUid"/> kalıcı benzersiz kimliktir (YBT.exe üretir; aynı yarışın yeniden aktarımı aynı kaydı günceller).</summary>
public sealed record CentralRace(long Id, string RaceUid, string Name, string RaceDate, string Organization, RaceState State, RaceDefinition Definition, int RowVersion,
    DateTime UploadedUtc, string UploadedBy, DateTime? ActivatedUtc, DateTime? StartedUtc, DateTime? FinishedUtc, int ConfigRevision = 0, string ConfigHash = "",
    DateTime? PublishedUtc = null)
{
    public bool IsLive => State is RaceState.Active or RaceState.Running;
}

/// <summary>Kontrol noktası ↔ saha bilgisayarı ataması. Reader'lar bilgisayarın envanterdeki reader'larıdır.</summary>
public sealed record RaceAssignment(long Id, long RaceId, string PointUid, long ComputerId, DateTime CreatedUtc, string CreatedBy);

/// <summary>
/// Revizyon 71: reader'ın son BİLDİRİLEN durumu. <paramref name="ComputerId"/> null = YBT.exe (ana makineye doğrudan bağlı reader) bildirdi. Renk
/// yalnızca bildirim güncelse (çevrimiçi penceresi) kullanılır; süresi dolmuş bildirim siyah gösterilir.
/// </summary>
public sealed record ReaderStatusRecord(long ReaderId, long? ComputerId, DateTime ReportedUtc, bool Connected, bool ClockVerified, double? OffsetMs, double? DriftMs,
    double? UncertaintyMs, DateTime? MeasuredUtc, string Detail);

/// <summary>Agent / YBT.exe'nin bildirdiği bir reader durumu (istek gövdesi).</summary>
public sealed record ReaderStatusReport(string? DeviceUid, bool Connected, bool ClockVerified, double? OffsetMs, double? DriftMs, double? UncertaintyMs, DateTime? MeasuredUtc, string? Detail);

public sealed record ClockSettings(int CheckSeconds, int ToleranceMs)
{
    public static readonly ClockSettings Default = new(30, 500);
}

/// <summary>Revizyon 73: bilgisayarın alındığını onayladığı görev. Yeniden eşleştirilen bilgisayarda önceki cihazın onayı geçersizdir (<paramref name="CredentialId"/>).</summary>
public sealed record TaskReceipt(long ComputerId, long CredentialId, string RaceUid, int Revision, DateTime ReceivedUtc);

/// <summary>Agent'ın heartbeat'teki "görev yerel diske kaydedildi" onayı.</summary>
public sealed record TaskAck(string? RaceUid, int Revision);

public sealed record RacePublish(string? Name, string? Date, string? Organization, IReadOnlyList<RaceDistanceDef>? Distances, IReadOnlyList<RacePlanItem>? Assignments,
    bool OfficialStart = false, bool CheckOnly = false)
{
    /// <summary>Revizyon 103: sporcu ↔ chip listesi (TagList + StartList eşleşmesi). Null = eski YBT.exe (kayıtlı liste değişmez).</summary>
    public IReadOnlyList<RaceChipAthlete>? ChipMap { get; init; }
}

/// <summary>
/// Revizyon 103: chip listesindeki bir sporcu. <paramref name="Key"/> YBT'nin iç sporcu kimliğidir (ad / göğüs no / telefon / e-posta / doğum tarihi
/// YOK); <paramref name="Group"/> resmi startı ayrı verilen yarış grubunun adı (yoksa null). Bir sporcunun birden çok chip'i olabilir.
/// </summary>
public sealed record RaceChipAthlete(string Key, string DistanceUid, string? Group, IReadOnlyList<string> Chips);

/// <summary>Revizyon 103: yarışın kayıtlı chip listesi (içerik JSON; <paramref name="Hash"/> içeriğin SHA-256 özeti).</summary>
public sealed record RaceChipMapRecord(long RaceId, string Hash, int Athletes, DateTime UpdatedUtc, string Content);

/// <summary>Revizyon 103: Agent'ın heartbeat ile bildirdiği yerel GEÇEN SPORCU sayımı (yalnızca gösterim; sunucu sayım yapmaz).</summary>
public sealed record DevicePassedReport(string? RaceUid, string? Attempt, int? Total, IReadOnlyList<DevicePassedItem>? Items, DateTime? ComputedUtc);

/// <param name="Count">Tekil geçen sporcu; null = sayılamadı (ör. ortak halıda Min Lap tanımsız).</param>
public sealed record DevicePassedItem(string? DistanceUid, string? PointUid, string? Role, int? Count, bool Started);

/// <summary>Bilgisayar başına SON bildirilen yerel sayım (geçmiş değil). <paramref name="Content"/> = kalemlerin JSON'u.</summary>
public sealed record DevicePassedRecord(long ComputerId, DateTime ReportedUtc, string RaceUid, string Attempt, int? Total, string Content);

public sealed record RaceUpload(string? Name, string? Date, string? Organization, IReadOnlyList<RaceDistanceDef>? Distances);
