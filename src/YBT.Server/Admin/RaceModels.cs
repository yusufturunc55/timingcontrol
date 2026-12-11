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

public sealed record RaceDistanceDef(string Uid, string Name, double Meters, IReadOnlyList<RacePointDef> Points);

public sealed record RaceDefinition(IReadOnlyList<RaceDistanceDef> Distances)
{
    /// <summary>Fiziksel nokta başına tek kayıt (bir nokta birden çok mesafede olabilir).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<RacePointDef> Points => Distances.SelectMany(d => d.Points).DistinctBy(p => p.Uid, StringComparer.Ordinal);
}

/// <summary>Merkezi yarış. <paramref name="RaceUid"/> kalıcı benzersiz kimliktir (YBT.exe üretir; aynı yarışın yeniden aktarımı aynı kaydı günceller).</summary>
public sealed record CentralRace(long Id, string RaceUid, string Name, string RaceDate, string Organization, RaceState State, RaceDefinition Definition, int RowVersion,
    DateTime UploadedUtc, string UploadedBy, DateTime? ActivatedUtc, DateTime? StartedUtc, DateTime? FinishedUtc)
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

public sealed record RaceUpload(string? Name, string? Date, string? Organization, IReadOnlyList<RaceDistanceDef>? Distances);
