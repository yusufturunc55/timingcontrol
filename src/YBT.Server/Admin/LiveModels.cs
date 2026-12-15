namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96: Agent'ın heartbeat ile bildirdiği yerel aktarım sayaçları (o anki yarış görevi ve denemesi için). Sayılar Agent'ın yerel
/// veritabanından okunur; sunucu bunları YALNIZCA gösterir (uydurmaz, toplamaz). Eski Agent bu alanı göndermez → null.
/// </summary>
public sealed record DeviceTransferReport(string? RaceUid, string? Attempt, long LocalTotal, long Sent, long Pending, long Rejected, DateTime? LastReadUtc,
    DateTime? LastTransferUtc, string? Message);

/// <summary>Bilgisayar başına SON bildirilen aktarım durumu (geçmiş değil).</summary>
public sealed record DeviceTransferRecord(long ComputerId, long CredentialId, DateTime ReportedUtc, string RaceUid, string Attempt, long LocalTotal, long Sent,
    long Pending, long Rejected, DateTime? LastReadUtc, DateTime? LastTransferUtc, string Message);

/// <summary>Merkezdeki saha okumalarının yarış özeti: (nokta, reader, bilgisayar) grupları, chip başına okuma sayısı ve dakika yoğunluğu.</summary>
public sealed record ChipReadAggregate(long Total, long Recent, IReadOnlyList<ChipReadGroupStat> Groups, IReadOnlyDictionary<string, long> Chips,
    IReadOnlyList<ChipReadMinute> Minutes);

public sealed record ChipReadGroupStat(string PointUid, string ReaderUid, long ComputerId, long Count, DateTime LastReceivedUtc, DateTime LastStoredUtc);

/// <summary>Nokta başına dakikalık okuma sayısı (Agent'ın okumayı aldığı an, UTC dakika başı).</summary>
public sealed record ChipReadMinute(string PointUid, DateTime MinuteUtc, int Count);

/// <summary>
/// Okuma sorgusu (yeniden eskiye). Boş / null süzgeç = süzme yok; BOŞ ama null olmayan liste = hiçbir kayıt (ör. ada uyan sporcu yok).
/// Reader zamanı metin aralığı reader'ın yerel saatiyle "yyyy-MM-dd HH:mm:ss.fff" biçimindedir (metin sıralaması = zaman sıralaması).
/// </summary>
public sealed record ChipReadQuery(string RaceUid, long? BeforeSeq, int Limit, IReadOnlyCollection<string>? Points = null, IReadOnlyCollection<string>? Readers = null,
    long? ComputerId = null, IReadOnlyCollection<string>? Chips = null, string? FromReaderTime = null, string? ToReaderTime = null);

/// <summary>YBT.exe'nin canlı anlık görüntüsünün saklanan hâli (içerik JSON metni).</summary>
public sealed record LiveSnapshotRecord(long RaceId, long Revision, DateTime ReceivedUtc, string Content);

/// <summary>
/// Revizyon 96: YBT.exe canlı anlık görüntüsü — yalnızca yetkili Web Admin "Canlı Veriler" ekranı için (herkese açık sayfaya GİRMEZ).
/// Resmi sonuç YBT.exe'de hesaplanır; sunucu bu geçişleri yeniden hesaplamaz, yalnızca ham okumaları bunlarla etiketler.
/// <paramref name="CrossingGapSeconds"/>: YBT'nin aynı geçişi birleştirdiği süre (tekrar okuma etiketi için).
/// </summary>
public sealed record LiveSnapshotUpload(long Revision, int CrossingGapSeconds, IReadOnlyList<LiveDistanceUpload>? Distances, IReadOnlyList<LiveAthleteUpload>? Athletes,
    IReadOnlyList<string>? StartReady = null);
// Revizyon 96 (2. aşama): StartReady = YBT.exe'de "Start Vermeye Hazır" (turuncu) durumundaki merkezi reader kimlikleri (yalnızca gösterim; start VERMEZ).

/// <param name="MinLapSeconds">YBT'deki En Kısa Geçerli Derece (0 = kapalı); yalnızca etiket.</param>
/// <param name="Attempt">Revizyon 99: mesafenin YBT.exe'deki güncel yarış denemesi (0 = eski YBT.exe, bilinmiyor).</param>
public sealed record LiveDistanceUpload(string Uid, string Name, int MinLapSeconds, int Attempt = 0);

/// <summary>
/// Sporcu: anahtar (YBT sporcu kimliği), göğüs no, ad, mesafe, resmi start (yerel saat metni, yoksa null), chip(ler) ve resmi geçişler.
/// Telefon / e-posta / doğum tarihi GÖNDERİLMEZ.
/// </summary>
public sealed record LiveAthleteUpload(string Key, string Bib, string Name, string DistanceUid, string Status, string? OfficialStart, IReadOnlyList<string>? Chips,
    IReadOnlyList<LivePassUpload>? Passes);

/// <summary>Resmi geçiş: nokta, resmi starttan derece (ms) ve kaynak ("chip" / "manual"). Tahmini derece GÖNDERİLMEZ.</summary>
/// <param name="Role">Revizyon 99: parkur yuvasının rolü ("start" / "checkpoint" / "finish"; ortak Start / Finish halısında aynı nokta iki yuvadadır). Eski YBT.exe null.</param>
public sealed record LivePassUpload(string PointUid, long GunMs, string Source, string? Role = null);
