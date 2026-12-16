namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 58: Web Admin verisinin kalıcı deposu. Sunucuda <see cref="PostgresAdminStore"/> (mevcut <c>ybt</c> veritabanı, sürümlendirilmiş
/// migration'lar); testlerde bellek içi uygulama. İş kuralları (doğrulama, yetki, parola) bu arayüzün ÜSTÜNDEKİ servislerdedir; depo yalnızca okur /
/// yazar. Değiştiren her işlem kendi işlem kaydıyla (<see cref="AuditEntry"/>) aynı veritabanı işleminde (transaction) yazılır.
/// Silme işlemi YOKTUR: kayıtlar devre dışı bırakılır.
/// </summary>
public interface IAdminStore
{
    /// <summary>Şemayı denetler; eksik migration'ları uygular (yalnızca ekler, hiçbir tabloyu silmez).</summary>
    Task<SchemaStatus> EnsureSchemaAsync(CancellationToken ct);

    /// <summary>Son bilinen şema durumu (veritabanına gitmez).</summary>
    SchemaStatus Schema { get; }

    // ---- kullanıcılar
    Task<int> CountUsersAsync(CancellationToken ct);
    Task<AdminUser?> FindUserAsync(string userName, CancellationToken ct);
    Task<AdminUser?> GetUserAsync(long id, CancellationToken ct);
    Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken ct);
    /// <summary>Yeni kullanıcı (Id yok sayılır). Aynı ad (büyük/küçük harf duyarsız) varsa <see cref="StoreDuplicateException"/>.</summary>
    Task<AdminUser> CreateUserAsync(AdminUser user, AuditEntry? audit, CancellationToken ct);
    /// <summary>Kullanıcının bütün alanlarını yazar (ad hariç).</summary>
    Task UpdateUserAsync(AdminUser user, AuditEntry? audit, CancellationToken ct);

    // ---- oturumlar
    Task CreateSessionAsync(SessionRecord session, CancellationToken ct);
    Task<SessionRecord?> FindSessionAsync(string tokenHash, CancellationToken ct);
    Task TouchSessionAsync(string tokenHash, DateTime lastSeenUtc, CancellationToken ct);
    Task RevokeSessionAsync(string tokenHash, DateTime atUtc, CancellationToken ct);
    /// <summary>Kullanıcının açık oturumlarını kapatır (<paramref name="exceptTokenHash"/> hariç).</summary>
    Task RevokeUserSessionsAsync(long userId, DateTime atUtc, string? exceptTokenHash, CancellationToken ct);
    Task<int> CountActiveSessionsAsync(long userId, DateTime nowUtc, CancellationToken ct);

    // ---- işlem kayıtları
    Task AddAuditAsync(AuditEntry entry, CancellationToken ct);
    /// <summary>En yeniden eskiye. <paramref name="search"/> kullanıcı / işlem / hedef / ayrıntıda geçen metin.</summary>
    Task<IReadOnlyList<AuditEntry>> ListAuditAsync(int limit, string? search, CancellationToken ct);

    // ---- envanter
    Task<IReadOnlyList<Computer>> ListComputersAsync(CancellationToken ct);
    Task<Computer?> GetComputerAsync(long id, CancellationToken ct);
    /// <summary>Id 0 → ekler; değilse <see cref="Computer.RowVersion"/> eşleşirse günceller (yoksa <see cref="StoreConflictException"/>). Envanter revizyonunu artırır.</summary>
    Task<Computer> SaveComputerAsync(Computer computer, AuditEntry audit, CancellationToken ct);
    Task<IReadOnlyList<Reader>> ListReadersAsync(CancellationToken ct);
    Task<Reader?> GetReaderAsync(long id, CancellationToken ct);
    Task<Reader> SaveReaderAsync(Reader reader, AuditEntry audit, CancellationToken ct);

    /// <summary>
    /// Revizyon 59: hiç bağlanmamış (son bağlantı yok) bilgisayarı siler — bağlı (atanmış) reader'ı varsa silmez. Satır sürümü eşleşmezse
    /// <see cref="StoreConflictException"/>. İşlem kaydı aynı işlemde yazılır. Bağlantı geçmişi olan cihaz silinmez (pasifleştirilir).
    /// </summary>
    Task DeleteComputerAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct);

    /// <summary>Revizyon 59: hiç bağlanmamış reader'ı siler (kurallar <see cref="DeleteComputerAsync"/> ile aynı).</summary>
    Task DeleteReaderAsync(long id, int rowVersion, AuditEntry audit, CancellationToken ct);
    /// <summary>Envanter her değiştiğinde artan sayı (YBT entegrasyonu önbelleği için).</summary>
    Task<long> GetInventoryRevisionAsync(CancellationToken ct);

    // ---- entegrasyon anahtarları
    Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken ct);
    Task<ApiKey?> FindApiKeyAsync(string keyHash, CancellationToken ct);
    Task<ApiKey> CreateApiKeyAsync(ApiKey key, AuditEntry audit, CancellationToken ct);
    Task RevokeApiKeyAsync(long id, DateTime atUtc, AuditEntry audit, CancellationToken ct);
    Task TouchApiKeyAsync(long id, DateTime atUtc, CancellationToken ct);

    // ---- cihaz eşleştirme (Revizyon 70)
    /// <summary>Yeni kod ekler; aynı bilgisayarın kullanılmamış eski kodlarını aynı işlemde geçersiz kılar (bilgisayar başına tek etkin kod).</summary>
    Task<PairingCode> CreatePairingCodeAsync(PairingCode code, AuditEntry audit, CancellationToken ct);
    /// <summary>Kullanılmamış, iptal edilmemiş ve süresi dolmamış kodlar.</summary>
    Task<IReadOnlyList<PairingCode>> ListActivePairingCodesAsync(DateTime nowUtc, CancellationToken ct);
    /// <summary>
    /// Tek işlemde: kodu kullanıldı yapar (yalnızca hâlâ etkinse — değilse <see cref="StoreConflictException"/>), bilgisayar devre dışıysa
    /// <see cref="AdminValidationException"/>, aynı bilgisayarın ve aynı Agent'ın etkin kimlik bilgilerini iptal eder, yenisini ekler, bilgisayarın son
    /// bağlantısını yazar, işlem kaydını ekler.
    /// </summary>
    Task<DeviceCredential> CompletePairingAsync(long codeId, DeviceCredential credential, AuditEntry audit, CancellationToken ct);
    Task<IReadOnlyList<DeviceCredential>> ListActiveCredentialsAsync(CancellationToken ct);
    /// <summary>Özete göre kimlik bilgisi (iptal edilmiş olsa da döner).</summary>
    Task<DeviceCredential?> FindCredentialAsync(string keyHash, CancellationToken ct);
    /// <summary>Heartbeat: kimlik bilgisinin son bağlantı / bildirilen bilgilerini ve bilgisayarın son bağlantısını yazar (yalnızca etkin kayıt).</summary>
    Task<bool> RecordHeartbeatAsync(long credentialId, DateTime atUtc, DeviceReport report, CancellationToken ct);
    /// <summary>Bilgisayarın etkin kimlik bilgilerini ve kullanılmamış kodlarını iptal eder. İptal edilen kimlik bilgisi sayısı döner.</summary>
    Task<int> RevokePairingAsync(long computerId, DateTime atUtc, AuditEntry audit, CancellationToken ct);

    // ---- merkezi yarışlar, reader durumu (Revizyon 71)
    Task<IReadOnlyList<CentralRace>> ListRacesAsync(CancellationToken ct);
    Task<CentralRace?> GetRaceAsync(long id, CancellationToken ct);
    Task<CentralRace?> FindRaceAsync(string raceUid, CancellationToken ct);
    /// <summary>Id 0 → ekler; değilse satır sürümü eşleşirse günceller (yoksa <see cref="StoreConflictException"/>).</summary>
    Task<CentralRace> SaveRaceAsync(CentralRace race, AuditEntry audit, CancellationToken ct);
    Task<IReadOnlyList<RaceAssignment>> ListRaceAssignmentsAsync(CancellationToken ct);
    Task<RaceAssignment> AddRaceAssignmentAsync(RaceAssignment assignment, AuditEntry audit, CancellationToken ct);
    Task RemoveRaceAssignmentAsync(long id, AuditEntry audit, CancellationToken ct);
    Task<IReadOnlyList<ReaderStatusRecord>> ListReaderStatusAsync(CancellationToken ct);
    /// <summary>Reader başına son bildirim (üzerine yazılır); bağlı reader'ın son görülmesini de yazar.</summary>
    Task SaveReaderStatusAsync(IReadOnlyList<ReaderStatusRecord> list, CancellationToken ct);
    // ---- yarış yayımlama ve görev onayları (Revizyon 73)
    /// <summary>Yarışı ve görevlerini TEK işlemde yazar (önceki görevlerin yerine). Başka etkin yarış varsa <see cref="StoreConflictException"/>; hiçbir şey değişmez.</summary>
    Task<CentralRace> PublishRaceAsync(CentralRace race, IReadOnlyList<RaceAssignment> assignments, AuditEntry audit, CancellationToken ct);
    /// <summary>Görevler Web Admin'de elle değişti: yapılandırma revizyonu artar, YBT.exe'nin son gönderimiyle eşitlik bozulur.</summary>
    Task TouchRaceConfigAsync(long raceId, DateTime utc, CancellationToken ct);
    Task<IReadOnlyList<TaskReceipt>> ListTaskReceiptsAsync(CancellationToken ct);
    /// <summary>Bilgisayarın son onayı; aynı yarış + revizyon yinelenirse ilk onay zamanı korunur.</summary>
    Task SaveTaskReceiptAsync(TaskReceipt receipt, CancellationToken ct);
    // ---- web sonuçları (Revizyon 91)
    /// <summary>
    /// Yarışın sonuç anlık görüntüsünü TEK işlemde yazar. Web kaydı yoksa sayısal kimlik (1001'den, tekrar kullanılmaz) verilir. Gelen revizyon kayıtlıdan
    /// küçük ya da eşitse hiçbir şey değişmez (<see cref="WebSaveResult.Accepted"/> false).
    /// </summary>
    Task<WebSaveResult> SaveWebResultsAsync(long raceId, WebResultsUpload data, WebCounts counts, DateTime utc, AuditEntry audit, CancellationToken ct);
    Task<IReadOnlyList<WebRace>> ListWebRacesAsync(CancellationToken ct);
    Task<WebRace?> GetWebRaceAsync(long webId, CancellationToken ct);
    /// <summary>Kayıtlı anlık görüntü (yoksa null).</summary>
    Task<WebResultsUpload?> GetWebResultsAsync(long raceId, CancellationToken ct);
    /// <summary>Yayın durumunu değiştirir; kayıtlar silinmez.</summary>
    Task<WebRace> SetWebPublicationAsync(long webId, WebPublication publication, DateTime utc, AuditEntry audit, CancellationToken ct);
    /// <summary>Revizyon 92: saha chip okumalarını ekler (aynı reader + aynı ham satır zaten varsa atlanır). Yeni eklenen sayısını döner.</summary>
    Task<int> SaveChipReadsAsync(IReadOnlyList<CentralChipRead> rows, CancellationToken ct);
    /// <summary>Revizyon 92: yarışın sıra numarası <paramref name="after"/>'dan büyük okumaları, artan sırayla.</summary>
    Task<IReadOnlyList<CentralChipRead>> ListChipReadsAsync(string raceUid, long after, int limit, CancellationToken ct);
    /// <summary>Revizyon 96: yarışın merkezdeki saha okumaları, süzgeçle, sıra numarası azalan (en yeni önce).</summary>
    Task<IReadOnlyList<CentralChipRead>> QueryChipReadsAsync(ChipReadQuery query, CancellationToken ct);
    /// <summary>Revizyon 96: okuma özeti — toplam, <paramref name="recentFromUtc"/> sonrası merkeze ulaşan, gruplar, chip sayıları, <paramref name="densityFromUtc"/> sonrası dakika yoğunluğu.</summary>
    Task<ChipReadAggregate> AggregateChipReadsAsync(string raceUid, DateTime recentFromUtc, DateTime densityFromUtc, CancellationToken ct);
    /// <summary>Revizyon 96: bilgisayarın son aktarım bildirimini yazar (bilgisayar başına tek satır).</summary>
    Task SaveDeviceTransferAsync(DeviceTransferRecord record, CancellationToken ct);
    Task<IReadOnlyList<DeviceTransferRecord>> ListDeviceTransfersAsync(CancellationToken ct);
    /// <summary>Revizyon 96: canlı anlık görüntüyü yazar; kayıtlı revizyon daha büyük ya da eşitse yazmaz (false).</summary>
    Task<bool> SaveLiveSnapshotAsync(LiveSnapshotRecord record, CancellationToken ct);
    Task<LiveSnapshotRecord?> GetLiveSnapshotAsync(long raceId, CancellationToken ct);
    // ---- uzaktan yönetim (Revizyon 96, 2. aşama)
    /// <summary>Komutu ve işlem kaydını TEK işlemde ekler. Aynı dolu istek kimliği varsa yenisi eklenmez, var olan döner.</summary>
    Task<DeviceCommand> CreateCommandAsync(DeviceCommand command, AuditEntry audit, CancellationToken ct);
    Task<DeviceCommand?> GetCommandAsync(string uid, CancellationToken ct);
    /// <summary>En yeni önce; <paramref name="computerId"/> null = bütün bilgisayarlar.</summary>
    Task<IReadOnlyList<DeviceCommand>> ListCommandsAsync(long? computerId, int limit, CancellationToken ct);
    /// <summary>Bekleyen / cihaza ulaşmış / uygulanan komutlar.</summary>
    Task<IReadOnlyList<DeviceCommand>> ListActiveCommandsAsync(CancellationToken ct);
    /// <summary>Koşullu güncelleme: kayıtlı durum <paramref name="expectedState"/> değilse hiçbir şey yazılmaz (false). İşlem kaydı aynı işlemde.</summary>
    Task<bool> UpdateCommandAsync(DeviceCommand command, string expectedState, AuditEntry? audit, CancellationToken ct);
    Task SaveDeviceHealthAsync(DeviceHealthRecord record, CancellationToken ct);
    Task<IReadOnlyList<DeviceHealthRecord>> ListDeviceHealthAsync(CancellationToken ct);
    // ---- geçen sporcu (Revizyon 103)
    /// <summary>Yarışın chip listesini yazar (yarış başına tek kayıt) ve işlem kaydını aynı işlemde ekler.</summary>
    Task SaveRaceChipMapAsync(RaceChipMapRecord record, AuditEntry audit, CancellationToken ct);
    /// <summary>Kayıtlı chip listesi (yoksa null). <paramref name="withContent"/> false = yalnızca özet / sayı (her heartbeat'te içerik okunmaz).</summary>
    Task<RaceChipMapRecord?> GetRaceChipMapAsync(long raceId, bool withContent, CancellationToken ct);
    Task SaveDevicePassedAsync(DevicePassedRecord record, CancellationToken ct);
    Task<IReadOnlyList<DevicePassedRecord>> ListDevicePassedAsync(CancellationToken ct);
    Task<string?> GetMetaAsync(string key, CancellationToken ct);
    Task SetMetaAsync(IReadOnlyList<(string Key, string Value)> values, AuditEntry audit, CancellationToken ct);
}
