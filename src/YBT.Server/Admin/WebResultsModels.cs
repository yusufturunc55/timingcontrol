namespace Ybt.Server.Admin;

/// <summary>Revizyon 91: sonuç sayfasının yayın durumu. Yayından kaldırma kayıtları SİLMEZ.</summary>
public enum WebPublication
{
    Hidden = 0,
    Provisional = 1,
    Final = 2,
}

/// <summary>
/// Revizyon 91: merkezi yarışın sayısal web kimliği ve sonuç özeti. <paramref name="WebId"/> veritabanı dizisinden (1001'den) gelir, bir kez verilir,
/// yarış adı değişse de, yarış yeniden gönderilse de değişmez; silinen kaydın numarası başka yarışa verilmez.
/// </summary>
public sealed record WebRace(long WebId, long RaceId, WebPublication Publication, long ResultsRevision, int Athletes, int Started, int Finished,
    DateTime CreatedUtc, DateTime UpdatedUtc, DateTime? ResultsUtc, DateTime? PublishedUtc);

/// <summary>Kontrol noktası (mesafenin parkur sırasıyla). Rol: start / checkpoint / finish.</summary>
public sealed record WebPoint(string Uid, string Name, string Role, double Meters);

/// <summary>Mesafe; <paramref name="Uid"/> = mesafenin alt kimliği (<c>{yarış}/d{n}</c>). Resmi start yerel saat metni (yoksa null).</summary>
public sealed record WebDistance(string Uid, string Name, double Meters, string? OfficialStart, IReadOnlyList<WebPoint> Points);

/// <summary>
/// Ara geçiş: <paramref name="GunMs"/> = resmi starttan geçen süre (milisaniye; Gun Time referansı). Kaynak: <c>chip</c> (gerçek reader okuması),
/// <c>manual</c> (operatör), <c>recalculated</c> (otomatik yeniden hesaplanan ara derece), <c>estimated</c> (tahmin; resmi değil).
/// </summary>
public sealed record WebSplit(string PointUid, long? GunMs, string Source);

/// <summary>
/// Sporcu ve sonucu. <paramref name="Key"/> yarış içinde kalıcı anahtar (YBT.exe sporcu kimliği; mükerrer kayıt oluşmaz). <paramref name="SeqNo"/> StartList
/// sıra numarasıdır, göğüs numarası DEĞİLDİR. İl / ilçe yalnızca yetkili sorgularda saklanır, herkese açık sayfada YAYINLANMAZ; telefon / e-posta /
/// doğum tarihi / chip numarası hiç gönderilmez (Revizyon 74).
/// </summary>
public sealed record WebAthlete(string Key, string SeqNo, string Bib, string FirstName, string MiddleName, string LastName, string Gender, string DistanceUid,
    string Club, string Category, string Country, string City, string Town, string Status, long? GunMs, long? MatMs, string FinishSource,
    int? RankOverall, int? RankGender, int? RankCategory, string Verification, IReadOnlyList<WebSplit> Splits);

/// <summary>
/// YBT.exe'nin gönderdiği sonuç anlık görüntüsü. <paramref name="Revision"/> artan sayıdır: eski (daha küçük ya da eşit) revizyon yeni düzeltmenin
/// üzerine YAZILMAZ.
/// </summary>
public sealed record WebResultsUpload(long Revision, IReadOnlyList<WebDistance> Distances, IReadOnlyList<WebAthlete> Athletes)
{
    /// <summary>Yarış adı / tarihi / organizasyonu (isteğe bağlı): yarış etkin ya da sürüyor DEĞİLSE yarış kaydının bu bilgileri güncellenir
    /// (durum, tanım ve saha görevleri değişmez). Web ID ve bağlantı değişmez.</summary>
    public string? Name { get; init; }
    public string? Date { get; init; }
    public string? Organization { get; init; }
}

/// <summary>Kayıt sonucu. <paramref name="Accepted"/> false = gelen revizyon kayıtlıdan eski; hiçbir şey değişmedi.</summary>
public sealed record WebSaveResult(WebRace Race, bool Accepted, bool Created);

public sealed record WebCounts(int Athletes, int Started, int Finished);

public sealed record WebPublicationRequest(string? Publication);
